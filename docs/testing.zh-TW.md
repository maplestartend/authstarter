# 測試與品質關卡

> 🌐 [English](./testing.md) · **繁體中文**

> 測試金字塔、為什麼 integration test 要對真實 PostgreSQL 執行，以及 coverage 是如何被強制把關的。
> ← 回到 [README](../README.zh-TW.md)。

## 金字塔 — 356 個 test case

| Project | Cases | 涵蓋範圍 | 真實 Postgres？ |
|---|---:|---|:-:|
| `Domain.UnitTests` | 16 | entity/value‑object 不變量（`RefreshToken` 生命週期、`EncryptedField` 防禦性複製 + 相等性） | — |
| `Application.UnitTests` | 104 | 隔離狀態下的 command/query handler + validator；唯一使用 NSubstitute 的專案 | — |
| `Infrastructure.UnitTests` | 116 | crypto（Argon2id、AES‑GCM、envelope、blind index）、JWT、email adapter | — |
| `Infrastructure.IntegrationTests` | 62 | 對**真實**的 Postgres container 執行的各項 service | ✅ |
| `Api.IntegrationTests` | 58 | 透過 `WebApplicationFactory<Program>` 走完整 pipeline 的 HTTP E2E | ✅ |
| **Total** | **356** | | |

> 「356」計算的是 **test case**（`[Fact]` + 每一筆 `[InlineData]`）；方法（method）數量是 316。整個 codebase 有 **5 個 test
> project**，不是 6 個。

這個形狀是刻意設計的：底層是大量快速、無依賴的 unit test（crypto 與 handler 邏輯，這裡的 bug 很細微、回饋應該要即時），
頂端則是一小段聚焦的 integration/E2E test，用來證明接線是真的——對真實資料庫、真實 HTTP pipeline 驗證。

## 框架

- **xUnit v3 搭配 Microsoft.Testing.Platform（MTP）** — 每個 test project 都是一個可執行的 test app，而不是 class
  library。runner 在 `global.json` 中被釘住（`"test": { "runner": "Microsoft.Testing.Platform" }`）。
- **斷言採用純 xUnit `Assert.*`** — 不使用 FluentAssertions/Shouldly（這是一個對 2026 年授權議題有所警覺的選擇，
  與 repo 其餘部分保持一致）。
- **NSubstitute** **只**用在 `Application.UnitTests`，而且只用在 **port 邊界**（`IIdentityService`、
  `IJwtTokenService`、`IRefreshTokenService`、…）。Infrastructure 與 integration test 使用**真實**的
  實作——把它們替換掉只會測到 mock，而不是實際的程式碼。
- Test method 命名採用以底線分隔的 `Given_When_Then`（`CA1707` 已在 `tests/Directory.Build.props` 中被抑制）。

## Integration test — Testcontainers + Respawn

為什麼不用 EF InMemory：它不遵守 `citext`、`jsonb`、原生 enum、foreign key 或 unique‑index 語意，所以
它會在這個專案所仰賴的資料庫行為上，恰恰給出假綠燈（false‑green）的結果。因此 integration test 是對真實的
**`postgres:17`** container 執行，透過 **Testcontainers**。

成本模型被壓得很低：

- **每個 assembly 一個 container。** 每個 integration assembly 宣告 `[assembly: AssemblyFixture(typeof(...))]`
  （xUnit v3），所以整個測試回合中 container 只**啟動一次**、只**遷移（migrate）一次**——`PostgresFixture`（Infra）
  與 `PostgresContainerFixture`（Api）。Api 的 `WebApplicationFactory` 子類別以 constructor 注入的方式收到
  fixture 的連線字串，並共用那唯一一個 container，而不是各自另起一個。
- **以 Respawn 做每測試（per‑test）隔離。** 每個 test class 都在 `IAsyncLifetime.InitializeAsync` 中透過
  `Respawner.ResetAsync` 重置資料——xUnit 會為每個 test method 建立全新的 class 實例，所以每個測試都從乾淨的
  table 集合開始。Respawner 會保留 schema、原生 enum type 與 `__EFMigrationsHistory`；它只清掉
  資料列（row）。（Respawn 的 string overload 預設是 SQL Server——PostgreSQL 需要一個明確開啟的
  `NpgsqlConnection`，這正是 fixture 傳入的。）
- **序列執行（serial execution）。** 兩個 integration assembly 都設定 `[assembly: CollectionBehavior(DisableTestParallelization =
  true)]`。共用 container + 每測試資料重置*必須*序列執行。Api assembly 還有第二個獨立的
  理由：多個 `WebApplicationFactory<Program>` 實例會在同一個 process 中啟動 `Program`，而 Serilog 的 bootstrap
  logger 是一個 **process 層級的 static**——並行啟動會競爭去凍結它（「the logger is already frozen」）。
- **確定性時間（deterministic time）。** 注入一個可設定的 `TestClock : TimeProvider`，讓 expiry/rotation 行為可以
  按需觸發，而不是靠 sleep 等待。

## 端到端演練 crypto（無 mock）

有兩個 helper 讓 E2E test 能扮演真實協定的*對面那一側*，而不是把它 stub 掉：

- **Passkey — 自建的 ES256 virtual authenticator**（`VirtualAuthenticator.cs`）。它以手工方式編碼 COSE
  EC2 P‑256 public key，並用 `System.Formats.Cbor` 產生一個 CBOR attestation object（`fmt:"none"`），且把 assertion
  簽成 ASN.1 **DER**（WebAuthn 要求 DER，而不是原始的 `r‖s`）。`PasskeyEndToEndTests` 跑完整的
  register‑begin → attestation → register‑complete → login‑begin → assertion → **server 發出自己的 JWT** 迴圈。
  （僅在測試中，`IdentityPasskeyOptions.ValidateOrigin` 被放寬，因為 in‑process TestServer 是 `http://`，
  而 Identity 內建的 origin 檢查會拒絕它——這是一個部署層面的控制，不是這個專案的程式碼。）
- **2FA — 自算的 RFC 6238 TOTP**（`Totp.cs`）。Identity 的 authenticator provider 只*驗證*碼（由
  使用者的 app 產生它們），所以測試自己算出一個有效的碼：HMAC‑SHA1、30 秒 step、dynamic truncation，
  基於 Base32 shared key。用來確認註冊（enrollment）並完成一次 2FA 登入。

## Coverage — ratchet gate

`scripts/coverage.sh`（本機透過 `make coverage` 執行，CI 中也會跑）就是品質關卡：

- **Collector：** `Microsoft.Testing.Extensions.CodeCoverage`（MTP 原生——VSTest 時代的 coverlet collector
  在這裡不適用）。**合併/報告（Merge/report）：** `dotnet-reportgenerator-globaltool`（一個釘住版本的 local tool）。
- 它會先清掉陳舊的 `TestResults`（這樣孤兒 coverage 檔就無法灌水數字），以 `--minimum-expected-tests 1`
  跑 5 個專案中的每一個（如果 runner 不知怎地跑了零個測試就會失敗），確認每個 coverage
  檔都存在，接著在**四個產品 assembly**（`Domain`、`Application`、`Infrastructure`、`Api`）上做合併。
  Migration 以及 `Microsoft.*`/`System.*` 會被過濾掉。
- **Ratchet 門檻：** 這道關卡的地板設在 **line ≥ 85% / branch ≥ 75%**，目前實測**約 89% line /
  80% branch**——門檻就壓在目前數字的略下方，以鎖住 coverage 並擋下退步；隨著 coverage 改善再往上調。
- 那個很小的 `AuthStarter.HealthCheck` 探針被刻意**排除**在 coverage assembly 之外（它是 container 管線的
  一部分，不是產品邏輯），所以這些數字反映的是真正的程式碼。

> 請逐專案（per project）執行，而不是 `dotnet test AuthStarter.slnx`——`.slnx` 這個聚合體在 MTP 下有時會回報
> 「zero tests executed」（`exit 5`），即使測試其實有跑。腳本與 CI 都是直接呼叫每個專案的 `.csproj`。

## Integration/E2E test 實際證明了什麼

有幾個超越「它回傳 200」的重點：

- **Refresh reuse → family 撤銷**被端到端證明：rotate 一個 token，重放（replay）舊的那一個，斷言整個
  family 都已失效（`AuthFlowEndToEndTests`）。
- **2FA 繞過被堵死：** 把一個 MFA pending token 當成 access token 使用，會回傳 401。
- **PII 在靜態時真的有加密：** 透過 API 寫入後，測試讀取原始欄位並斷言它是不透明的
  `bytea`，然後再解密讀回。
- **Keyset pagination 跨頁不漏、不重複，** 包括當多筆 note 被釘在
  同一個 `CreatedAt` 時（測試刻意製造這個平手；複合式 `(CreatedAt, Id)` cursor 會打破它）。
- **並行不變量成立：** 並行的 profile 更新會產生**至少一個**成功，任何失敗都是
  `409`（絕不會是 `500`）；同一個 email 的並行註冊會產生**恰好一個**成功，其餘則是乾淨的
  conflict。

← 回到 [README](../README.zh-TW.md) · 另見 [`deployment.md`](./deployment.zh-TW.md)
