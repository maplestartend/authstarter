# AuthStarter

> 🌐 [English](./README.md) · **繁體中文**

> 一個可直接 clone 下來執行的 **C# / .NET 10 + PostgreSQL** 後端範本，展示**現代身分驗證**
> （JWT access + 輪替式 refresh token、Passkeys/WebAuthn、TOTP 2FA、email 確認/重設、可選的 Google OIDC）
> 以及**應用密碼學**（Argon2id 密碼雜湊、搭配 envelope key 的 AES‑256‑GCM 欄位加密，以及
> blind index）。以 **Clean Architecture** 打造，完整容器化，針對**真實的 PostgreSQL** 測試，並由
> CI 把關。這裡的每一項技術選擇都經得起檢驗、都能被辯護——而這份 README 解釋了背後的*為什麼*。

[![CI](https://github.com/maplestartend/authstarter/actions/workflows/ci.yml/badge.svg)](./.github/workflows/ci.yml)
[![CodeQL](https://github.com/maplestartend/authstarter/actions/workflows/codeql.yml/badge.svg)](./.github/workflows/codeql.yml)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-336791)](https://www.postgresql.org/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](./LICENSE)

> ℹ️ 映像檔的 `org.opencontainers.image.source` 來源標記會由 CI 從 GitHub repo context 自動填入，不需手動修改。

---

## 🎮 Live Demo

> **網址：** **<https://authstarter-api.onrender.com>** ——
> 依 [`docs/deployment-render.md`](./docs/deployment-render.zh-TW.md) 以 [`render.yaml`](./render.yaml) 部署。

- **Demo UI**——根路徑 **`/`** 供應一個手寫的同源示範主控台（選配旗標 `Demo__Ui__Enabled`；
  零建置、零 CDN）：註冊 → 確認信箱 → 登入、看 access token 倒數與 **refresh token 輪替**、
  掃 QR 啟用 **TOTP 2FA**、註冊 **passkey 並以它免密碼登入**（WebAuthn——這正是 UI 由 API
  自己供應的原因：challenge 存在同源 cookie 裡）、建立 **AES-256-GCM 加密筆記**。主控台支援
  **中英雙語**（依瀏覽器語言自動偵測，header 一鍵切換）。
- **Demo 帳號**——部署會 seed 一個信箱已確認、可直接登入的示範帳號（`Demo__SeedUser__*` 旗標）：
  **Email / 密碼：**`demo@authstarter.dev` / `Demo-AuthStarter-2026!`。註冊流程也能操作，
  但本 demo 透過測試用 SMTP 網域寄信、只能送達維運者信箱——建議直接從 demo 帳號開始體驗。
- **互動式 API 文件**——Scalar UI 在 **`/scalar/v1`**（OpenAPI 3.1 在 `/openapi/v1.json`），
  正式環境由選配的 `Docs__Enabled` 旗標開啟。
- **30 秒導覽：**開 **`/`** → 用 demo 帳號登入（或自己註冊）→ 按 **Refresh tokens**、
  看 refresh token 當場輪替 → 啟用 **TOTP 2FA**（掃 QR，登入變成兩階段）→ 註冊一把
  **passkey**，登出後免密碼登回來 → 建立一篇**加密筆記**。偏好裸 HTTP？一切也都在 **`/scalar/v1`**。
- ⏳ **免費層冷啟動：**執行個體閒置約 15 分鐘後會休眠——**第一個請求可能要等最多一分鐘**才會醒來，
  之後的請求就快了。

| 登入（passkey 優先） | TOTP 2FA 啟用 |
|---|---|
| ![Demo UI 登入畫面](./docs/screenshots/demo-ui-signin.png) | ![Demo UI 儀表板與 otpauth QR](./docs/screenshots/demo-ui-2fa-enroll.png) |

---

## 目錄

- [為什麼有這個專案](#為什麼有這個專案)
- [內容一覽](#內容一覽)
- [快速開始](#-快速開始)
- [架構](#-架構) · 深入細節 → [`docs/architecture.md`](./docs/architecture.zh-TW.md)
- [身分驗證與 token 生命週期](#-身分驗證與-token-生命週期) · 深入細節 → [`docs/authentication.md`](./docs/authentication.zh-TW.md)
- [密碼學](#-密碼學) · 深入細節 → [`docs/cryptography.md`](./docs/cryptography.zh-TW.md)
- [安全模型](#-安全模型)
- [API 一覽](#-api-一覽) · 完整參考 → [`docs/api.md`](./docs/api.zh-TW.md)
- [設定與機密](#-設定與機密) · 完整參考 → [`docs/configuration.md`](./docs/configuration.zh-TW.md)
- [測試與品質關卡](#-測試與品質關卡) · 深入細節 → [`docs/testing.md`](./docs/testing.zh-TW.md)
- [容器化、CI/CD 與維運](#-容器化cicd-與維運) · 深入細節 → [`docs/deployment.md`](./docs/deployment.zh-TW.md)
- [我刻意省略的部分（以及原因）](#-我刻意省略的部分以及原因)
- [設計決策重點](#-設計決策重點)
- [技術堆疊](#-技術堆疊)
- [授權](#-授權)

---

## 為什麼有這個專案

我是一名後端工程師，而「現代登入 + 密碼學，做對」是一個容易做到*幾乎*正確、卻出乎意料地難以做到*完全*正確的主題。
這個 repo 就是我對「讓我看看你會怎麼為一個真實服務打造身分驗證」的回答——一個單一、自成一體的 API，其中：

- **happy path 是 100% 完整的**（register → confirm → login → 存取受保護的資源 → refresh → logout），
- **通常會被輕描淡寫帶過的安全細節都被實作並測試了**（refresh‑token reuse detection、
  alg‑confusion pinning、anti‑enumeration、IDOR prevention、nonce discipline、blind indexing），以及
- **維運的部分是真實的**（chiseled 非 root 映像檔、digest pinning、鎖定版本的依賴還原、一個帶有
  SAST + 映像檔 + 機密掃描的 CI gate，以及一個絕不會在啟動時競態的 migration‑bundle 部署方式）。

它刻意是**一個 API，而不是微服務藍圖**。當一個更大的系統會改變答案時
（獨立的 identity provider、RS256 + JWKS、CQRS/outbox），我會明說並解釋升級路徑，而不是在今天就過度設計。

---

## 內容一覽

| 領域 | 重點 |
|---|---|
| **Auth** | Register / login / logout、JWT access（15 min，HS256 + `kid`）、**帶有 family reuse detection 的輪替式 refresh token**、role + **resource‑based**（owner‑only access）授權 |
| **現代登入** | **Passkeys / WebAuthn**（.NET 10 內建）、帶 recovery code 的 **TOTP 2FA**、email 確認、密碼重設、可選的 **Google OIDC**（config‑gated） |
| **Crypto** | **Argon2id** 雜湊（m=64 MiB, t=3, p=1）搭配透明 rehash + 可選的 pepper、**AES‑256‑GCM** 欄位加密（AEAD，AAD = 欄位名稱）、**envelope encryption**（由內嵌的 `kid` 選出 DEK）、供密文可搜尋的 **HMAC blind index** |
| **Data** | PostgreSQL 17、EF Core 10 + Npgsql、`citext` email、由 client 產生的 **UUIDv7** key、原生 PG **enum**、`jsonb` + **GIN**、**keyset** pagination、code‑first migration |
| **可上線（Production‑ready）** | RFC 9457 ProblemDetails、FluentValidation、Serilog（compact JSON、header redaction）、OpenTelemetry traces/metrics、per‑IP rate limiting、health check、OpenAPI 3.1 + Scalar |
| **品質** | **381 個測試案例**——xUnit v3 單元測試 + 針對真實 Postgres 的 **Testcontainers** 整合測試（每個 assembly 一個 container + Respawn）、coverage ratchet gate、GitHub Actions CI（CodeQL、Trivy、gitleaks、dependency‑review） |

**2026 供應鏈意識**內建其中：這個 repo 刻意避開了在 2025 年轉為商業授權或引發贊助爭議的套件——
**MediatR**（→ 一個約 30 行手寫的 dispatcher）、**AutoMapper**（→ 扁平的手寫 DTO）、
**FluentAssertions v8** / **Moq**（→ 樸素的 xUnit `Assert` + NSubstitute）、**Duende**（→ 不自架 IdP）。
知道*該避開什麼、以及為什麼*，本身就是一項重要的設計判斷。

---

## 🚀 快速開始

整個技術堆疊——API + PostgreSQL 17 + pgAdmin——用一個指令就能起來。

```bash
cp .env.example .env          # then fill in the secrets (each is documented inline)
make up                       # = docker compose up --build -d
```

| 是什麼 | 在哪裡 |
|---|---|
| API + **Scalar** API explorer（dev） | <http://localhost:8080/scalar/v1> |
| OpenAPI 3.1 文件（dev） | <http://localhost:8080/openapi/v1.json> |
| Liveness / Readiness 探針 | <http://localhost:8080/health/live> · <http://localhost:8080/health/ready> |
| pgAdmin（dev 便利工具） | <http://localhost:5050> |

> 若 `Jwt__SigningKey`、`Crypto__Keys__k1` 或 `Crypto__BlindIndexKey` 未設定，compose 檔會**快速失敗（fail fast）**
> （由 `${VAR:?}` 把關）——機密絕不會被烤進映像檔。用
> `openssl rand -base64 48`（JWT）與 `openssl rand -base64 32`（key）來產生它們。

**不使用 Docker 在本機執行**（需要一個可連到的 PostgreSQL，以及 `dotnet-ef` local tool）：

```bash
dotnet tool restore
dotnet ef database update --project src/AuthStarter.Infrastructure --startup-project src/AuthStarter.Api
dotnet run --project src/AuthStarter.Api
```

在 **Development** 環境下，這個 app 不需要任何機密就能啟動：它會產生**暫時性的記憶體內（ephemeral in‑memory）** HS256 / AES / HMAC key
（並附帶警告記錄下來），並在啟動時遷移 schema。在 **Production** 環境下這些逃生門會關閉，若缺少真正的機密，
app 會**快速失敗**——它絕不會用一個 placeholder key 對外服務。

> **Windows / PowerShell** 若沒有 `make`：請執行
> [`Makefile`](./Makefile) 中所示、底層的 `dotnet` / `docker compose` 指令（`make help` 會列出每個 target）。

常見任務：

```bash
make build         # dotnet build -c Release
make test          # all 381 test cases (integration tests need Docker)
make coverage      # collect coverage, merge a report, enforce the ratchet gate
make migration name=AddSomething   # scaffold an EF migration
make bundle        # produce the self-contained migration bundle for gated prod deploys
make down          # stop the stack
```

---

## 🧱 架構

**Clean Architecture**——依賴永遠指向**內部**。Domain 對框架一無所知；Application 層定義 Infrastructure
所實作的 *port*（介面）；Api 則是 composition root。

```
        ┌─────────────────────────────────────────────────────────┐
        │  Api  (thin controllers, middleware pipeline, DI root)   │
        │   - controllers delegate to ISender, map ErrorOr → HTTP  │
        │   - JWT bearer validation, CORS, rate limiting, authz    │
        └───────────────┬─────────────────────────┬───────────────┘
                        │ depends on              │ injects impls of
                        ▼                         ▼
        ┌───────────────────────────┐   ┌─────────────────────────────────┐
        │  Application (use cases)  │   │  Infrastructure (adapters)       │
        │   - Command/Query+Handler │◄──│   - EF Core, Identity store      │
        │   - port INTERFACES:      │   │   - Argon2id, AES-GCM, blind idx │
        │     IIdentityService,     │   │   - JWT issue, refresh rotation  │
        │     IFieldEncryptor, ...  │   │   - email, background cleanup    │
        │   - hand-rolled dispatcher│   └──────────────┬──────────────────┘
        └─────────────┬─────────────┘                  │
                      │ depends on                     │ depends on
                      ▼                                ▼
        ┌─────────────────────────────────────────────────────────┐
        │  Domain (pure)  — entities, value objects, zero framework │
        │   RefreshToken, SecureNote, EncryptedField, NoteCategory  │
        └─────────────────────────────────────────────────────────┘
```

**Identity 的取捨（一項設計決策）：** ASP.NET Core Identity **只被當作 credential store 使用**——它
免費提供了 account lockout、email confirmation、2FA 與 passkey 的底層機制。與 Identity 綁定的型別
（`AppUser : IdentityUser<Guid>`）住在 `Infrastructure/Identity`；Application 層只透過
port（`IIdentityService`、`IUserProfileService`……）碰它們。有意思的部分——**Argon2id 雜湊、JWT 簽發、
refresh‑token 輪替/reuse detection**——都是手寫的，而不是委派給 Identity。純粹的 domain entity
（`RefreshToken`、`SecureNote`）留在 Domain。

**沒有 MediatR。** 一個約 30 行的 `ISender` / `IRequestHandler` dispatcher（`Application/Common/Messaging`）
會為每個 request type 快取一個 closed invoker，因此穩定狀態下只需一次 dictionary lookup + 一次 virtual call
——沒有 per‑request reflection。

完整的專案樹、**Vertical Slice vs Clean vs layered** 的討論、dependency‑rule 的理由，以及 DI
lifetime 慣例（stateless → Singleton、touch DB → Scoped、到處注入 `TimeProvider`）都在
**[`docs/architecture.md`](./docs/architecture.zh-TW.md)**。

---

## 🔑 身分驗證與 token 生命週期

登入會簽發**一對 token**：

- **Access token**——一個短命的（**15 min**）、自成一體的 **JWT**，以 **HS256** 搭配 `kid` header 簽章，
  只攜帶最少量的 claim（`sub`、`jti`、`role`），且**不含 PII**。每個 request 都以 `Authorization: Bearer` 送出。
- **Refresh token**——一個高熵的**不透明（opaque）**值（`RandomNumberGenerator.GetBytes(64)`，base64url）——*不是*
  GUID。資料庫**只儲存它的 SHA‑256 hash**，絕不儲存原始值。它帶有一個到期時間（**7 days**）、一個
  `RevokedAt`、一個 `ReplacedByTokenHash`，以及一個 **`Family`** id。

```mermaid
sequenceDiagram
    actor C as Client
    participant API as AuthStarter API
    participant DB as PostgreSQL

    C->>API: POST /auth/login (email, password)
    API->>DB: verify Argon2id hash, check lockout & email-confirmed
    Note over API: rehash transparently if cost increased
    API-->>C: 200 { access JWT (15m), refresh (7d, opaque) }

    C->>API: GET /users/me  (Authorization: Bearer <access>)
    API-->>C: 200 (JWT validated: HS256 pinned, ClockSkew=0)

    Note over C,API: access token expires
    C->>API: POST /auth/refresh (refresh)
    API->>DB: SHA-256 lookup → atomic compare-and-swap rotate
    API-->>C: 200 { new access, new refresh } (same family)
```

**輪替（Rotation）+ reuse detection** 是大多數教學會跳過的部分。每次 refresh 時，舊的那一列都會被**輪替**
（撤銷，並記錄其後繼者的 hash），使用一個**原子的條件式 `UPDATE`**（compare‑and‑swap），如此兩個
並行的 refresh 就無法讓 family 分岔。如果一個**已撤銷的** refresh token 再次被提出——也就是一個被竊取、
已被輪替掉的 token 的特徵——伺服器會將其視為竊盜，並**撤銷整個 family**，強迫使用者重新登入。

```mermaid
flowchart TD
    A[POST /auth/refresh with token] --> B{SHA-256 hash found?}
    B -- no --> E1[401 refresh_token.invalid]
    B -- yes --> C{RevokedAt set?}
    C -- "yes (reuse!)" --> R[Revoke WHOLE family] --> E2[401 refresh_token.reused]
    C -- no --> D{Expired?}
    D -- yes --> E3[401 refresh_token.expired]
    D -- no --> F{CAS claim succeeds?}
    F -- "no (concurrent)" --> E4[409 refresh_token.conflict]
    F -- yes --> G[Issue successor, same family] --> OK[200 new token pair]
```

一個 `BackgroundService` 會定期**只刪除已到期的** refresh 列（`ExecuteDeleteAsync`，每小時一次）——已撤銷
但尚未到期的列會被保留，好讓 reuse detection 仍能運作。

除了密碼之外，AuthStarter 還提供完整的現代登入組合，每一項都有文件並經過 E2E 測試：

| 方法 | 這裡怎麼運作 |
|---|---|
| **TOTP 2FA** | 登入變成兩階段：階段 1 在一個**獨立 audience**（`{aud}.2fa`）上回傳一個**短命的 MFA token**，帶有 `purpose=mfa_pending` claim，因此它**無法**被當作 access token 重放；階段 2（`/auth/login/2fa`）用它 + 一組 TOTP/recovery code 換取真正的那一對 token。 |
| **Passkeys / WebAuthn** | .NET 10 內建的 passkey API；伺服器驗證 attestation/assertion 時**不會**植入登入 cookie，然後簽發**我們自己的 JWT**。Passkey 被視為強（主要）驗證——不需要額外的 2FA 步驟。 |
| **Email 確認 / 重設** | Identity 的 token provider + 一個可插拔的 `IAccountEmailSender`（dev 記錄連結，prod 透過 SMTP 寄送）。重設會使該使用者**所有**的 refresh token 失效並清除 lockout。 |
| **Google OIDC** | 可選且 **config‑gated**（未設定時回傳 404）。在 Google 驗證使用者後，我們**自行簽發我們的 JWT**（不使用 Identity cookie）；2FA 仍會被強制執行，且只有**email 已驗證**的身分才能連結/建立帳號。 |

完整的 token‑lifecycle 敘述、**HS256 → RS256/ES256 + JWKS** 的升級故事、給 SPA 用的 **BFF / one‑time‑code
cookie 遞送**選項，以及 external‑login 的**帳號連結（account‑linking）**威脅備註，都在
**[`docs/authentication.md`](./docs/authentication.zh-TW.md)**。

---

## 🔐 密碼學

這個 repo 釐清了一個最常被混淆的概念：**encoding ≠ encryption ≠ hashing。** 三者都出現在這裡，且都被正確使用：

| 技術 | 可逆？ | 用途 | 實作 |
|---|---|---|---|
| **Encoding**（Base64/Base64Url） | 可逆，無 key——*不是*安全機制 | 把不透明 token 與密文做 wire‑formatting | BCL `Base64Url` |
| **Encryption**（AES‑256‑GCM） | 可逆，**需要 key** | 靜態的 PII（note 內容、full name、DOB） | BCL `AesGcm`（AEAD） |
| **Hashing / KDF**（Argon2id） | **不可逆**（單向） | 密碼 | Konscious Argon2id |

- **密碼 → Argon2id**（`m=64 MiB, t=3, p=1`，16‑byte salt，32‑byte 輸出）。完整的 **PHC‑encoded** 字串會被
  儲存，因此 cost 會隨 hash 一起帶著走，當你調高 cost 時，登入會**透明地 rehash**。一個可選的
  應用程式層級 **pepper**（Argon2 `KnownSecret`，保存在 DB 之外）意味著單靠一份資料庫 dump 是無法被暴力破解的。
- **PII → AES‑256‑GCM**（AEAD = 機密性**與**完整性）。每次加密都使用一個全新的 96‑bit CSPRNG
  **nonce**；**AAD 就是欄位名稱**，因此一段密文不能被悄悄地搬到另一個欄位。存在磁碟上的
  `bytea` payload 是自我描述的：`[ version | kidLen | kid | nonce(12) | ciphertext | tag(16) ]`。一段被竄改或
  被錯置的密文會拋出 `AuthenticationTagMismatchException`——**絕不會被吞掉**。
- **可搜尋的密文 → blind index。** GCM 密文是不透明的，因此等值查詢（例如以姓名找使用者）會使用一個
  獨立的 **HMAC‑SHA256** 欄位，計算於正規化後的值之上，並以獨立於加密 key 的 key 來 key。
- **Envelope encryption。** 資料以由 `Crypto:ActiveKeyId` 選出的 **DEK** 加密；內嵌的 `kid`
  讓已被輪替掉的 key 仍能解密舊資料。key **輪替很便宜**——加一把 key、把 `ActiveKeyId` 往上調、把舊
  id 留著即可。（在 prod，一把永不離開 KMS 的 KEK 會包住這些 DEK。）

Nonce discipline、2³² 的 rekey 預算、為什麼 GCM 的 nonce reuse 是災難性的，以及為什麼 **Data Protection**
只適用於短命的狀態（而非長期的 PII），都涵蓋在 **[`docs/cryptography.md`](./docs/cryptography.zh-TW.md)**。

---

## 🛡 安全模型

| 顧慮 | 如何處理 |
|---|---|
| **User enumeration** | Register / resend‑confirmation / forgot‑password 一律回傳**相同的中性 200**；login / passkey‑login 失敗回傳一個**通用的 401**；「查無此使用者」與「密碼錯誤」無從區分，並透過一次 dummy hash 使 timing 一致化。 |
| **IDOR / 物件層級授權** | 已驗證的端點**絕不信任由 body 提供的 user id**——id 取自 token 的 `sub`，且 command 會被改寫為 `with { UserId = GetUserId() }`。一個你不擁有的 note 會回傳與一個不存在的 note **相同的 404**（不洩漏其存在性），由一個 resource‑based 的 `AuthorizationHandler` 強制執行。 |
| **Token 竊盜** | Refresh reuse → **family 撤銷**；access token 釘住 `ValidAlgorithms = [HS256]`（擋掉 `alg:none` / alg‑confusion）、`ClockSkew = Zero`，並驗證 issuer/audience/lifetime/key。 |
| **暴力破解（Brute force）** | 所有 auth 端點都有 per‑IP 的 fixed‑window **rate limiting**（預設 10 / 60 s，`429` + `Retry-After`）；5 次失敗後帳號 **lockout** 15 min；Argon2id 讓每次猜測都很昂貴。 |
| **機密衛生（Secret hygiene）** | 機密存在 env var / user‑secrets / KMS——**絕不**放在 `appsettings.json`、repo 或映像檔的分層裡。`.env` 有被 gitignore（`.env.example` 才是提交進版控的範本）；CI 會執行 **gitleaks**；設定錯誤會在啟動時**快速失敗**。 |
| **靜態的 PII** | 在碰到資料庫之前就以 AES‑256‑GCM 加密；DB 永遠只看得到不透明的 `bytea`。日誌**絕不**包含 `Authorization` / `Cookie` header。 |
| **傳輸（Transport）** | `UseHttpsRedirection` + **HSTS**（`UseHsts`，僅在非 Development）；prod 的 Postgres `sslmode=require`。TLS 通常在 reverse proxy 終結（見 [`docs/deployment.md`](./docs/deployment.zh-TW.md)）。 |

---

## 📇 API 一覽

所有路由都以 URL‑segment 版本化於 **`/api/v1`** 之下；發生錯誤時回應為 RFC 9457 `application/problem+json`，
並攜帶 `traceId` + `correlationId`。Auth‑family 端點有 rate limit。

| 群組 | 代表性端點 | Auth |
|---|---|---|
| **Auth** `…/auth` | `POST register · login · login/2fa · refresh · logout · confirm-email · forgot-password · reset-password` | anonymous |
| **2FA** `…/auth/2fa` | `GET status` · `POST enroll · enroll/confirm · disable · recovery-codes` | bearer |
| **Passkeys** `…/auth/passkeys` | `POST register/begin · register/complete · login/begin · login/complete` · `GET /` · `PUT/DELETE {id}` | mixed |
| **External** `…/auth/external` | `GET google/start · google/callback`（config‑gated → 關閉時 404） | anonymous |
| **Notes** `…/notes` | `POST /` · `GET /{id}` · `GET /`（owner‑scoped、AES‑GCM 內容、keyset paging） | bearer |
| **Users** `…/users` | `GET/PUT me` · `GET /`（admin‑only、keyset paging） | bearer / admin |

完整的端點參考（每一條路由、狀態碼、request/response 結構、RFC 9457 錯誤模型，以及一個可
直接複製貼上的端到端 curl 流程）都在 **[`docs/api.md`](./docs/api.zh-TW.md)**。在 Development 執行時，可於
`/scalar/v1` 取得即時、可試玩的文件——正式環境亦可由選配的 `Docs:Enabled` 旗標開啟（預設關閉；
公開 demo 即以此開啟）。

---

## ⚙️ 設定與機密

設定遵循 **Options pattern**，並帶有**快速失敗驗證**（`ValidateOnStart`）。非機密的調校
放在 [`appsettings.json`](./src/AuthStarter.Api/appsettings.json)；**每一項機密都是從**
環境 / user‑secrets / KMS **注入的**。環境變數使用標準的 `__` → `:` 慣例（例如
`Crypto__Keys__k1`）。

當缺失或設錯時會在 **production 快速失敗**的項目有：JWT signing key（必須能 base64 解碼成 ≥ 32 bytes）、
AES DEK 與 blind‑index key、`Email:Provider=Smtp` 卻沒有 host、在 Development 之外使用 `Email:Provider=Logging`
（那會把重設 token 記進日誌）、超出範圍的 token lifetime、無效的 CORS origin / proxy IP / OTLP URL、
啟用了 `Demo:SeedUser` 卻缺 email/密碼（或密碼不符 Identity 政策），以及更多。

另有三個為公開 demo 部署準備的**選配、預設關閉**旗標（都記載於
[`.env.example`](./.env.example)）：`Docs__Enabled`（在 Development 之外開啟 OpenAPI + Scalar）、
`Demo__SeedUser__*`（啟動時走正規的 `UserManager` 路徑冪等地 seed 一個信箱已確認的 demo 帳號——
Argon2id 與密碼政策全部沿用），以及 `DataProtection__PersistKeysToDatabase`（把 key ring 持久化到
Postgres，讓重啟不會使未使用的信件連結／進行中的 passkey 流程失效）。

完整的逐鍵參考（section、是否為 secret、default、驗證、dev‑only flag）以及完整的 secret + PII
衛生故事都在 **[`docs/configuration.md`](./docs/configuration.zh-TW.md)**。

---

## 🧪 測試與品質關卡

**381 個測試案例**，形塑成一個金字塔：

| 專案 | 案例數 | 範圍 | Postgres？ |
|---|---:|---|:-:|
| `Domain.UnitTests` | 16 | entity / value‑object 不變式 | — |
| `Application.UnitTests` | 104 | handler + validator（NSubstitute 只用在 port 邊界） | — |
| `Infrastructure.UnitTests` | 135 | crypto、JWT、email 適配器 | — |
| `Infrastructure.IntegrationTests` | 67 | services 針對**真實** Postgres | ✅ |
| `Api.IntegrationTests` | 59 | 透過 `WebApplicationFactory<Program>` 的全流程 HTTP E2E | ✅ |

- 整合測試使用 **Testcontainers**（`postgres:17`）——**每個 assembly 一個 container**（`[assembly:
  AssemblyFixture]`，只啟動 + 遷移一次），並以 **Respawn** 在測試之間重置資料。絕不使用 EF InMemory，
  因為它不遵守 `citext` / `jsonb` / native‑enum / FK 語意。
- Passkey 的 E2E 使用一個**自建的 ES256 virtual authenticator**（`System.Formats.Cbor`）；2FA 的 E2E 自行計算
  **RFC 6238 TOTP**——因此密碼學的來回（round‑trip）是端到端真正被演練的，而非被 mock。
- 斷言是**樸素的 xUnit `Assert`**（不用 FluentAssertions/Shouldly）；mocking 用 **NSubstitute**，僅限於
  Application 層的 port 介面。
- **Coverage ratchet gate**（`scripts/coverage.sh`，也在 CI 中執行）：MTP‑native 的 code coverage 由
  ReportGenerator 在 4 個產品 assembly 上合併，下限訂在 **line ≥ 85% / branch ≥ 75%**（實測約 89% / 80%）。

測試基礎設施的設計、Respawn/serial‑execution 的理由，以及 virtual‑authenticator 的細節都在
**[`docs/testing.md`](./docs/testing.zh-TW.md)**。

---

## 📦 容器化、CI/CD 與維運

- **映像檔：** 多階段 `sdk:10.0 → aspnet:10.0-noble-chiseled`，**兩者都以 `@sha256` digest 釘住**，以
  內建的**非 root** `app` 使用者在 port **8080** 上執行。Restore 是**以 `--locked-mode`**針對已提交的
  `packages.lock.json`，以達成 bit‑reproducible 的建置。一個極小、無依賴的 **`HEALTHCHECK` 探針**（`healthcheck.dll`）
  會打 `/health/ready`，因為 chiseled 沒有 shell/curl。
- **Compose（dev）：** API + `postgres:17` + pgAdmin；API 以 `cap_drop: ALL` + `no-new-privileges` 執行，並有一個
  **1 GiB** 的記憶體上限（依 resident baseline + 各 64 MiB 的並行 Argon2id 來估算——512 MiB 會在負載下 OOM）。
  機密由 `${VAR:?}` 把關。
- **CI（`.github/workflows/ci.yml`）：** `build → test（coverage gate）→ image‑scan（**Trivy**，遇到 HIGH/CRITICAL 就失敗）
  → migration‑bundle`，外加 **gitleaks** 與 PR 的 **dependency‑review**；**CodeQL** 在 push/PR 以及每週執行。**每個
  action 都釘在一個完整的 commit SHA** 上，預設的 `GITHUB_TOKEN` 是 `contents: read`，write scope 則逐 job 授予。
- **部署模型：** prod **不在啟動時遷移**（副本會競態於一個只套用了一半的 schema）。CI 會發佈一個
  **自成一體的 migration bundle**，作為一個 gated step 來執行；提升（promote）**與被掃描過相同的 image digest**
  （build‑once、promote）。在 Kubernetes 裡，把 **liveness → `/health/live`**（process 起來、不含 DB）與
  **readiness → `/health/ready`**（Postgres 可達）接起來。

Dockerfile 逐步解說、完整的 CI job graph、branch‑protection 的必要檢查、lockfile 的陷阱，以及
擴展（scaling）的備註都在 **[`docs/deployment.md`](./docs/deployment.zh-TW.md)**。想架**免費的公開 demo**
（Render + Neon + 免費 SMTP，含 demo 專用旗標與免費層的 Argon2id 調參），請照
**[`docs/deployment-render.md`](./docs/deployment-render.zh-TW.md)**——藍圖是 [`render.yaml`](./render.yaml)。

---

## 🧯 我刻意省略的部分（以及原因）

- **一個自架的 OIDC/identity server**（Duende/OpenIddict）。對單一 API 而言是殺雞用牛刀；在多服務規模下
  正確的做法是把簽發移到一個真正的 IdP——我描述那個升級，而不是把它做一半。
- **RS256 / ES256 + JWKS。** 對一個同時簽發與驗證的自成一體 API 而言，HS256 是正確的。`kid`
  header 與服務接縫（service seam）都已就位，因此切換到非對稱 key + 一個 JWKS 端點是一個乾淨的、
  加法式的變更——見 [`docs/authentication.md`](./docs/authentication.zh-TW.md)。
- **SMS 2FA。** 容易受 SIM‑swap 攻擊且成本高；TOTP + passkey 能更好地涵蓋同樣的需求。
- **API 本身內的 Cookie/BFF token 遞送。** Token 走在 response body / `Authorization` header 裡，因此
  這個範本保持與 SPA 及 mobile 無涉。BFF / one‑time‑code cookie 模式（IETF 建議的
  瀏覽器姿態）作為 production 前端選項記錄在文件中。
- **MediatR / AutoMapper / FluentAssertions / Moq / Duende。** 因 2026 年的授權/供應鏈原因而避開（見
  [內容一覽](#內容一覽)）。
- **一個全域的 Argon2 併發閘（concurrency gate）。** 被點名為已知的 production 強化項目——Argon2 的 64 MiB/hash
  在重負載下需要一個併發上限（per‑IP 的 rate limit 只節流單一來源，並不是一個全域上限）。

---

## 💡 設計決策重點

1. **Hashing vs encryption vs encoding**——各自何時適用，以及為什麼密碼*絕不*被加密。
2. **Refresh 輪替 + reuse detection**——family 撤銷如何擊敗一個被竊、被重放的 token，以及為什麼
   輪替是一個原子的 compare‑and‑swap。
3. **HS256 vs RS256/ES256 + JWKS**——何時切換，以及 `kid` 如何啟用 key 輪替。
4. **AES‑GCM 作為 AEAD**——nonce discipline、AAD = 欄位名稱、供搜尋的 blind index、供便宜 key 輪替的
   envelope encryption。
5. **搭配 Identity 的 Clean Architecture**——透過 port 讓 Domain 保持純粹，同時仍取用 Identity 的底層機制。
6. **Resource‑based 授權**——表達 role/claim 無法表達的「owner‑only access」規則。
7. **2026 套件授權意識**——辨識並繞開已商業化的依賴。
8. **依設計區分 dev 與 prod**——migrate‑on‑startup、ephemeral key，以及 email 傳輸都是刻意不同的，且每個
   差異都會安全地失敗（fail safe）。

---

## 🧰 技術堆疊

| 顧慮 | 選擇 |
|---|---|
| Runtime / 語言 | **.NET 10**（LTS）+ **C# 14** |
| Web | ASP.NET Core Web API，thin controllers |
| 資料庫 | **PostgreSQL 17**（釘版本） |
| ORM | **EF Core 10** + Npgsql 10.0.2（pooled `NpgsqlDataSource`） |
| Credential store | ASP.NET Core Identity（僅作 store） |
| JWT | `Microsoft.IdentityModel.JsonWebTokens`（簽發）+ `JwtBearer`（驗證），HS256 + `kid` |
| 密碼雜湊 | **Argon2id**（`Konscious.Security.Cryptography.Argon2`） |
| 欄位加密 | **AES‑256‑GCM**（BCL `AesGcm`）+ EF `ValueConverter` |
| 驗證 | **FluentValidation 12**，透過一個手動的 action filter |
| Result/error | **ErrorOr** + `AddProblemDetails` → **RFC 9457** |
| API 文件 | 內建 **OpenAPI 3.1** + **Scalar** UI |
| API 版本化 | **Asp.Versioning**（URL segment `/api/v1`） |
| Rate limiting | 內建 `RateLimiter`（per‑IP、429 + ProblemDetails） |
| Logging | **Serilog**（compact JSON 到 stdout、header redaction） |
| Tracing/metrics | **OpenTelemetry**（ASP.NET Core / HttpClient / runtime / Npgsql、OTLP） |
| Health | `AspNetCore.HealthChecks.NpgSql`（`/health/live`、`/health/ready`） |
| 測試 | **xUnit v3**（MTP）+ NSubstitute + **Testcontainers** + Respawn |
| Container | chiseled 非 root、port 8080、digest‑pinned |
| CI/CD | **GitHub Actions**（CodeQL、Trivy、gitleaks、dependency‑review），SHA‑pinned |

---

## 📄 授權

[MIT](./LICENSE)——把它當作你自己服務的起點。
