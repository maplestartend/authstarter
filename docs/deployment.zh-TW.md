# 容器化、CI/CD 與維運

> 🌐 [English](./deployment.md) · **繁體中文**

> AuthStarter 如何建置、發布、部署，以及在正式環境中執行。
> ← 回到 [README](../README.zh-TW.md)。

## 容器映像

一份 multi-stage 的 [`Dockerfile`](../Dockerfile)：

- **建置階段** `mcr.microsoft.com/dotnet/sdk:10.0`，**執行階段**
  `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled` — **兩者皆以 `@sha256:` digest 釘住**，而非浮動的 tag，
  因此映像可重現、供應鏈可稽核。（Dependabot 的 **docker** 生態系會更新這些 digest；用
  `docker buildx imagetools inspect <image> --format '{{.Manifest.Digest}}'` 取得目前的 digest。）
- **Chiseled + non-root。** 執行階段的 base 沒有 shell、套件管理器，也沒有多餘的 userland — 攻擊面極小 —
  且映像以內建的 **`app`** 使用者（UID 64198）執行，絕不使用 root，並監聽非特權連接埠 **8080**。
- **Layer cache、locked-mode restore。** 只有相依性資訊清單（`global.json`、`Directory.*.props`、各個
  `.csproj` + `packages.lock.json`）會在 `dotnet restore --locked-mode` 之前先被複製進來，因此除非相依性真的改變，
  否則會重用 restore layer。若某個 `packages.lock.json` 與其 `.csproj` 不相符，`--locked-mode` 就會失敗 — 逐位元
  可重現，相依性漂移也無法偷渡進來。
- **`.editorconfig` 會在編譯前被複製進 build context。** 它帶著 analyzer 的調校設定，以及 EF migrations 的
  `generated_code` 豁免；少了它，即使本機建置是綠燈，`TreatWarningsAsErrors` 也會讓映像內的 `dotnet publish` 失敗。
  （相對地，`.dockerignore` **絕不能**把它排除掉。）
- **健康探測。** chiseled 沒有 `curl`，因此會將一個微型、零相依的 console app
  （[`src/AuthStarter.HealthCheck`](../src/AuthStarter.HealthCheck) → `healthcheck.dll`）與 API 一起發布，
  並作為 Docker 的 `HEALTHCHECK`：它以 3 秒逾時 GET `/health/ready`，只有在 HTTP 200 時才以 `0` 結束。
- **來源追溯（Provenance）。** 會蓋上 OCI 的 `org.opencontainers.image.*` label（title、description、version、
  revision、license）。`version`／`revision`／`source` 是 CI 的 build args：**`source` label 會自動從** GitHub repo
  的 context 填入（`--build-arg IMAGE_SOURCE=${{ github.server_url }}/${{ github.repository }}`），因此在任何 fork 上
  都正確，無需手動修改。（`OWNER/REPO` 這個預設值只會出現在單純的本機 `docker build`。）
- **Graceful shutdown。** exec-form 的 `ENTRYPOINT ["dotnet","AuthStarter.Api.dll"]` 讓 dotnet 成為 PID 1，因此它會
  收到 `SIGTERM`，ASP.NET Core 會排空進行中的請求並乾淨地關閉連線池。

建置出來的映像約 ~64 MiB。

## 本機環境 — docker-compose

[`docker-compose.yml`](../docker-compose.yml) **僅供開發用**（正式環境使用 Kubernetes/Helm + migration bundle）。
它會執行三個服務：

| Service | Image | Notes |
|---|---|---|
| `postgres` | `postgres:17` | `pg_isready` healthcheck；具名 volume；512 MiB 上限 |
| `api` | 由 `./Dockerfile` 建置 | `cap_drop: ALL` + `no-new-privileges`、**1 GiB** 上限、`${VAR:?}` 機密守門 |
| `pgadmin` | `dpage/pgadmin4:latest` | 僅供開發便利用途（唯一刻意不釘版本的 tag） |

有兩個值得特別點出的強化細節：

- **執行期強化：** API 容器會 drop **所有** Linux capabilities 並禁止權限提升 — 一個監聽 8080 的 .NET app
  不需要任何 capability。它在 `cap_drop: ALL` 下仍維持健康。
- **記憶體配置與 Argon2id：** API 上限是 **1 GiB**，而不是看似更理所當然的 512 MiB。Argon2id 每次密碼雜湊會用掉
  **64 MiB**（`m=65536`）；加上約 ~150 MiB 的常駐基線，只要在 512 MiB 下有幾個同時進行的登入／註冊，就會突破上限並
  觸發 cgroup 的 OOM-kill → 重啟迴圈。1 GiB 可容納約 ~10 個同時進行的雜湊。在正式環境中，**請依預期的並行量來配置
  記憶體，並在雜湊路徑上加一道全域並行閘門**（per-IP 的 rate limit 只會節流單一來源，並非全域並行上限）。
- **機密**以 `${VAR:?...}` 守門（`Jwt__SigningKey`、`Crypto__Keys__k1`、`Crypto__BlindIndexKey`）— 若未設定，
  compose 會直接中止，因此不會有任何東西帶著烤死的預留位置（placeholder）啟動。

## CI/CD — GitHub Actions

[`.github/workflows/ci.yml`](../.github/workflows/ci.yml) 會在 push／PR 到 `main` 時執行。預設的 `GITHUB_TOKEN` 在
頂層是 **`contents: read`**；write 權限則逐 job 授予。Concurrency 會取消被取代的 **PR** run，但絕不會取消 `main`
的驗證。

```
build ──┬──▶ test            (coverage ratchet gate; Testcontainers postgres:17)
        ├──▶ image-scan      (docker build → Trivy, fails on HIGH/CRITICAL → SARIF upload)
        └──▶ migration-bundle (self-contained linux-x64 efbundle artifact)
dependency-review  (PR only, fail-on-severity: high)
gitleaks           (full-history secret scan)
```

- **`build`** — 先 `dotnet restore --locked-mode`，接著 `dotnet build -c Release`。
- **`test`** — 以 `COVERAGE_CONFIG=Release` 執行 `bash scripts/coverage.sh`；並上傳覆蓋率報告。
- **`image-scan`** — 建置映像一次，並用 **Trivy** 掃描它（`severity HIGH,CRITICAL`、`ignore-unfixed`、
  `exit-code 1`），將 SARIF 上傳到 code scanning。
- **`migration-bundle`** — `dotnet ef migrations bundle --self-contained -r linux-x64` → 上傳為 artifact（受閘門
  控管的部署步驟；見下文）。
- **每一個第三方 action 都釘在完整的 commit SHA 上**（並附上版本註解），因此被入侵或被重新打 tag 的 action 無法
  悄悄改變行為。
- **`.github/workflows/codeql.yml`** 會在 push／PR **以及每週**執行 CodeQL（`csharp`、`security-and-quality`），
  以便捕捉新發布的規則。
- **Dependabot** 會讓 NuGet（分組為 `microsoft` / `testing`）、GitHub Actions，以及 **docker** base-image 的
  digest 保持更新。

### Branch protection — required checks

對 `main`，要求以下 status check 必須通過才能 merge：**`build`**、**`test`**（coverage 閘門）、**`image-scan`**
（Trivy）、**`gitleaks`**、**`dependency-review`** 以及 **`CodeQL`**。同時也要求 PR review 與線性／保持最新的分支。
這讓「CI 綠燈」真正意味著「以可重現方式建置、以真實 Postgres 測試過、沒有 HIGH/CRITICAL 的映像漏洞、沒有外洩的
機密、沒有高風險的相依性變更、也沒有新的 SAST 發現」。

## 可重現建置 — NuGet lockfile

`Directory.Build.props` 設定了 `RestorePackagesWithLockFile=true`，因此每個專案都有一份提交進版控的
`packages.lock.json`，釘住**整棵 transitive 相依樹**（精確版本 + hash）。Dockerfile 與 CI 都以 `--locked-mode`
還原，只要某個 lockfile 與其 `.csproj` 不同步就會失敗。**當你變更某個套件時，必須重新 restore 以更新 lockfile**，
否則 locked-mode 的還原就會失敗。

> **咬過這個專案的坑：** MSBuild 的 `.props`／`.csproj` 中的 XML 註解**絕不能**包含雙連字號 `--`（那在 XML 註解
> 裡是非法的）。`Directory.Build.props` 裡出現 `--` 會讓整個檔案的 parse 壞掉，進而清空每一個 property（包含
> `TargetFramework`），並讓每個專案以 `NETSDK1013` 失敗。請讓 MSBuild 註解保持沒有 `--`。

## 部署模型 — 遷移但不搶跑

正式環境**不會在啟動時遷移。** 多個 replica 在開機時都呼叫 `Database.Migrate()` 會彼此搶跑，可能留下套用到一半的
schema。改為採用以下做法：

1. CI 發布一份**自我包含的 migration bundle**（`efbundle`，linux-x64）作為 artifact。
2. 部署時將該 bundle 作為**單一受閘門控管的步驟**執行（單一 runner，在 app rollout 之前），如此一來 schema 變更是
   受控、可稽核，且絕不會並行。
3. 接著 app rollout 會晉升（promote）在 CI 中建置並掃描過的**同一個映像 digest** — **build once、promote the
   artifact**，絕不為每個環境重新建置。

（僅在 Development 時，`Program.cs` 才會為了方便而在啟動時遷移。）

### 遷移歷史

| # | Migration | Purpose |
|---|---|---|
| 1 | `InitialCreate` | Identity schema + `refresh_tokens` + `secure_notes`；`citext`、原生 `note_category` enum、`jsonb` + GIN、UUIDv7 keys、unique `TokenHash` index |
| 2 | `EmailUniqueIndex` | 將 `EmailIndex` 升級為 `NormalizedEmail` 上的 **unique** index |
| 3 | `AddPasskeys` | Identity **schema v3** `AspNetUserPasskeys` table + 更嚴謹的欄位型別 |
| 4 | `MapNoteCategoryEnum` | no-op（記錄原生 enum 的模型對應；無 schema delta） |
| 5 | `AddSecureNotesKeysetIndex` | 複合 keyset index `(OwnerId, CreatedAt DESC, Id DESC)`，並移除單欄的 owner index |
| 6 | `AddUserProfilePii` | 加密的 PII 欄位 + blind-index + users keyset index `(CreatedAt DESC, Id DESC)` |
| 7 | `AddDataProtectionKeys` | 供選配「DB 持久化 Data Protection key ring」用的 `DataProtectionKeys` table（`DataProtection:PersistKeysToDatabase` 旗標；旗標關閉時該表閒置不用） |

> 產生 passkey（schema-v3）的 migration，需要 design-time factory 透過 `UseApplicationServiceProvider` 提供一個
> 帶有 `SchemaVersion = Version3` 的 `IdentityOptions` — 因為基底的 `IdentityDbContext` 是從 application service
> provider 讀取 schema version，而非從 context 的 property。測試 fixtures 也如法炮製，好讓它們的模型符合 v3 的
> snapshot。

## Kubernetes 注意事項

- **Probe：** liveness → **`/health/live`**（行程存活，不執行任何檢查 — 一次短暫的 DB 抖動不該害 pod 被殺掉），
  readiness → **`/health/ready`**（會驗證 Postgres，因此流量不會被導向一個無法服務的 pod）。
- **機密**以 `Secret` 支撐的環境變數（或 CSI/KMS driver）提供，絕不放進映像或 ConfigMap。
- **TLS** 通常在 ingress/proxy 端終結；app 使用 `UseHttpsRedirection`，並在非 Development 時發出 **HSTS**
  （`UseHsts` → `Strict-Transport-Security`）。它預期會從受信任的 proxy 收到 `X-Forwarded-*`（請據此設定
  `ForwardedHeaders:KnownProxies`／`KnownNetworks`，好讓還原出的 scheme 正確）。若前端 proxy 已經設了 HSTS，
  請擇一來源，以避免重複的 header。
- **資源：** 依上面 Argon2id 64 MiB/hash 的算式為記憶體設定 `requests`／`limits`；在擴大登入吞吐量之前，
  請先考量全域的雜湊並行閘門。

← 回到 [README](../README.zh-TW.md) · 另見 [`configuration.md`](./configuration.zh-TW.md)、[`testing.md`](./testing.zh-TW.md)
