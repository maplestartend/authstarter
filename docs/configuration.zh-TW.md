# Configuration & secret/PII hygiene

> 🌐 [English](./configuration.md) · **繁體中文**

> 每一個設定鍵、機密從何而來，以及哪些狀況會 fail-fast。
> ← 回到 [README](../README.zh-TW.md)。

## 設定是如何載入的

套用預設的 ASP.NET Core 載入鏈：`appsettings.json` → `appsettings.{Environment}.json` → **user-secrets**
（Development）→ **環境變數** → 命令列。環境變數使用標準的 `__` →
`:` 對應（例如 `Crypto__Keys__k1` 會綁定到 `Crypto:Keys:k1`）。

有兩項原則貫穿整個設定面：

1. **只有非機密的調校參數會放在 `appsettings.json`。** 每一個機密都是從環境 /
   user-secrets / KMS 注入的——絕不 commit 進版本庫。
2. **設定錯誤會 fail-fast。** Options 以 `ValidateOnStart` 綁定（crypto 的部分則由一個 startup
   hosted service 強制執行），因此錯誤的值會直接中止啟動，而不是在執行期才以 500 的形式浮現。

> 本 app 從 `Observability__*` 這組鍵讀取它的 OpenTelemetry 設定，**而非**標準的 `OTEL_*` SDK
> 環境變數——這與其他地方一致採用的 `__` 慣例是一致的。

## Key 參考

Legend：**🔒 = secret**（絕不 commit）；*dev-only* = 一個在正式環境會關閉的開發用逃生口。

### `Jwt`

| Key（`__` 形式） | 🔒 | Default | 驗證 |
|---|:-:|---|---|
| `Jwt__Issuer` | | `https://authstarter.local` | 必填、不可空白 |
| `Jwt__Audience` | | `authstarter.api` | 必填、不可空白 |
| `Jwt__SigningKey` | 🔒 | — | base64 解碼後須 **≥ 32 bytes**（HS256）；**prod 必填** |
| `Jwt__KeyId` | | `hs256-1` | 必填、不可空白（會寫入 `kid`） |
| `Jwt__AccessTokenMinutes` | | `15` | 範圍 1–1440 |
| `Jwt__RefreshTokenDays` | | `7` | 範圍 1–365 |
| `Jwt__TwoFactorTokenMinutes` | | `5` | 範圍 1–60 |
| `Jwt__AllowEphemeralDevelopmentKey` | | `false`（dev 為 `true`） | *dev-only* |

若 `SigningKey` 為空白**且**開發旗標為開啟，會在 **options 層**產生一把 32-byte 的記憶體內 HS256 金鑰
（讓 issuer 與 validator 共用同一把），並記錄一則警告。重新啟動後 token 會失效。

### `Crypto`

| Key（`__` 形式） | 🔒 | Default | 驗證 |
|---|:-:|---|---|
| `Crypto__ActiveKeyId` | | `k1` | 必須存在於 `Crypto:Keys` 中 |
| `Crypto__Keys__<id>` | 🔒 | — | 每一把 base64 解碼後須 **剛好 32 bytes**（AES-256）；**prod 必填** |
| `Crypto__BlindIndexKey` | 🔒 | — | base64 的 HMAC-SHA256 金鑰，須**獨立於** DEK；**prod 必填** |
| `Crypto__PasswordPepper` | 🔒 | empty | 選填的 base64（≥ 16 bytes）Argon2 pepper |
| `Crypto__AllowEphemeralDevelopmentKeys` | | `false`（dev 為 `true`） | *dev-only* |
| `Crypto__PasswordHashing__MemorySizeKib` | | `65536`（64 MiB） | Argon2 成本 |
| `Crypto__PasswordHashing__Iterations` | | `3` | Argon2 成本 |
| `Crypto__PasswordHashing__DegreeOfParallelism` | | `1` | Argon2 成本 |
| `Crypto__PasswordHashing__SaltSizeBytes` | | `16` | |
| `Crypto__PasswordHashing__HashSizeBytes` | | `32` | |

當開發旗標為開啟時，缺少的金鑰會以 ephemeral 的記憶體內金鑰取代（並警告：*現在加密的資料在重新啟動後將無法
解密*）。當旗標關閉時（正式環境），缺少／無效的金鑰會中止啟動。

### `Email` 與 `App`

| Key（`__` 形式） | 🔒 | Default | 驗證 |
|---|:-:|---|---|
| `Email__Provider` | | `Smtp`（dev 為 `Logging`） | **在 Development 以外會拒絕 `Logging`**（否則會把 reset token 寫進 log） |
| `Email__FromAddress` | | `no-reply@authstarter.local` | 必填、須為有效 email |
| `Email__FromName` | | `AuthStarter` | |
| `Email__Smtp__Host` | | — | **當 `Provider=Smtp` 時必填** |
| `Email__Smtp__Port` | | `587` | 範圍 1–65535 |
| `Email__Smtp__UseStartTls` | | `true` | |
| `Email__Smtp__UserName` | | — | |
| `Email__Smtp__Password` | 🔒 | — | secret |
| `Email__Smtp__TimeoutSeconds` | | `10` | 範圍 1–300——SMTP 對話中**每一步網路操作**（連線、每次讀／寫）各自的逾時（一次寄信含多個來回，最壞總時長為其數倍）。MailKit 自身預設每步約 120s；此上限避免黑洞的出站 SMTP 讓背景 dispatcher 每封信卡那麼久（請求路徑只入列、不受影響） |
| `Email__PerRecipientCooldownSeconds` | | `60` | 範圍 0–3600（`0`＝停用）——冷卻內對同一收件者、**同一用途**（確認信與重設信各自獨立計）的第二封信會被**靜默略過**（端點照樣回中性成功，維持反列舉）。公開 demo 的反轟炸／免費配額保護；單機記憶體實作 |
| `Email__QueueCapacity` | | `100` | 範圍 1–10000——背景寄信佇列的容量（信件由 hosted dispatcher 背景送出、不在請求內同步寄；佇列滿時丟棄並記 Warning）。佇列在記憶體內：停機時未送出的信會丟失（非持久化 outbox） |
| `App__PublicBaseUrl` | | `https://authstarter.local`（dev：`http://localhost:5080`） | 必填、須為絕對的 http/https URL |
| `App__EmailConfirmationPath` | | `/confirm-email` | |
| `App__PasswordResetPath` | | `/reset-password` | |

### 橫切面（Cross-cutting）

| Key（`__` 形式） | 🔒 | Default | 驗證 |
|---|:-:|---|---|
| `RateLimiting__Auth__PermitLimit` | | `10` | ≥ 1 |
| `RateLimiting__Auth__WindowSeconds` | | `60` | ≥ 1 |
| `RateLimiting__Auth__QueueLimit` | | `0` | ≥ 0 |
| `RefreshTokenCleanup__Enabled` | | `true` | |
| `RefreshTokenCleanup__Interval` | | `01:00:00` | 啟用時必須 **> 0** |
| `Cors__AllowedOrigins__<n>` | | `[]`（**空 = 拒絕所有跨來源**） | 絕對的 http/https authority，不含 path/query/fragment |
| `ForwardedHeaders__KnownProxies__<n>` | | `[]` | 有效的 IP；空白會略過 |
| `ForwardedHeaders__KnownNetworks__<n>` | | `[]` | 有效的 CIDR；空白會略過 |
| `ForwardedHeaders__ForwardLimit` | | `1` | |
| `Observability__ServiceName` | | `AuthStarter` | |
| `Observability__OtlpEndpoint` | | `""`（空 = 進行 instrument，但不匯出） | 有設值時須為絕對 URI |
| `Passkey__ServerDomain` | | `""`（空 = 從 host header 推斷 RP ID） | 正式環境請明確設定 |
| `Authentication__Google__ClientId` | | — | 兩者都必須設定才能啟用 Google 登入 |
| `Authentication__Google__ClientSecret` | 🔒 | — | secret |
| `ConnectionStrings__Postgres` | 🔒 | dev only（committed 的 placeholder） | 必填 |
| `Docs__Enabled` | | `false` | 選配：在 Development 之外開啟 OpenAPI + Scalar（公開 demo 用） |
| `Demo__SeedUser__Enabled` | | `false` | 選配：啟動時 seed 一個信箱已確認的 demo 帳號（冪等） |
| `Demo__SeedUser__Email` | | — | **啟用時必填** |
| `Demo__SeedUser__Password` | 🔒 | — | **啟用時必填**；須通過 Identity 密碼政策（≥ 12 字元） |
| `Demo__Ui__Enabled` | | `false`（Development 為 `true`） | 選配：在 `/` 供應同源 demo UI（`wwwroot/`）——關閉時完全不掛靜態檔案 middleware |
| `DataProtection__PersistKeysToDatabase` | | `false` | 選配：把 key ring 持久化到 `DataProtectionKeys` table |

CORS 與 ForwardedHeaders **絕不會啟用「全部允許」模式**：空的 CORS 清單會拒絕所有跨來源（絕不採用
`AllowAnyOrigin`），而 ForwardedHeaders 只會在 loopback 預設之上**追加**受信任的 proxy／network
（它絕不會清除既有設定，因此 `X-Forwarded-For`——也就是 rate-limit 的 partition key——無法被不受信任的用戶端偽造）。
CORS 的 credentials 是刻意**不**啟用的（token 是透過 `Authorization` header 傳遞，而非 cookie）。

## 正式環境中有哪些會 fail-fast

當下列任一項缺少或無效時，啟動會中止（而不是繼續提供服務）：JWT signing key（缺少／非 base64／
< 32 bytes）、AES DEK 或 blind-index key（缺少／長度錯誤）、`ActiveKeyId` 未存在於
`Keys` 中、`Email:Provider=Smtp` 卻 host 為空、**在 Development 以外設定 `Email:Provider=Logging`**、無效的
`App:PublicBaseUrl`、超出範圍的 SMTP 埠／SMTP 逾時／寄信冷卻／寄信佇列容量／token 存活時間／rate-limit 值、啟用狀態下 `RefreshTokenCleanup:Interval ≤ 0`、
啟用了 `Demo:SeedUser` 卻 email／密碼為空（或密碼被 Identity 政策拒絕），
或是無效的 CORS origin／proxy IP／CIDR／OTLP endpoint。

兩個 dev-only 旗標（`Jwt:AllowEphemeralDevelopmentKey`、`Crypto:AllowEphemeralDevelopmentKeys`）預設為 `false`，
且僅在 `appsettings.Development.json` 中為 `true`。它們讓 app 能在**沒有機密**的情況下啟動，方法是產生
ephemeral 的記憶體內金鑰——一律伴隨一則記錄下來的警告，且絕不會在正式環境發生。

## 機密衛生（Secret hygiene）

- **機密放在哪裡：** Development → user-secrets／`.env`（已 gitignore）。正式環境 → 環境變數 +
  一個 secrets manager／KMS。`appsettings.json` 只放非機密的調校參數；每一個機密鍵在那裡都會被省略。
- **Envelope／KEK：** 在正式環境中，AES DEK 由一把絕不離開 KMS 的 KEK 包覆（wrap），因此輪換 KEK
  只需重新包覆 DEK——不需要大量重新加密。
- **VCS：** `.gitignore` 會忽略 `.env`、`*.env`、`secrets.json`、`appsettings.*.local.json`，同時白名單放行已
  commit 的 `.env.example` 範本（內含 `REPLACE_WITH_…` placeholder）。CI 會執行 **gitleaks**，其 `.gitleaks.toml`
  只 allowlist 範例檔的 placeholder，避免它們讓掃描誤判。任何不小心被 commit 進去的機密都必須**輪換**——
  git history 是永久的。

> 注意：`appsettings.Development.json` 中**確實**含有一組開發用的 PostgreSQL 連線字串，密碼是 placeholder
> `change-me-in-real-life`。這是一個僅供開發用的 placeholder（已被 gitleaks allowlist），並非真實的
> credential——正式環境是從環境讀取連線字串。

## PII 衛生（PII hygiene）

- 已加密的 PII 欄位（`SecureNote.Content`、`AppUser.FullName`／`DateOfBirth`）在資料庫中是 AES-256-GCM 的
  ciphertext——DB 永遠只會看到不透明的 `bytea`。可搜尋的 PII（full name）另外還有一個 HMAC 的 **blind
  index**，讓管理員能在不接觸明文的情況下做精確查找。
- **JWT 中不含 PII**——access token 只帶有 `sub`、`jti`、`role`。
- **log 中不含機密**——Serilog 的 request logging 只記錄 method／path／status／elapsed 以及三個非機密的 context
  欄位；`Authorization`／`Cookie`／`Set-Cookie` 絕不會被寫進 log。

← 回到 [README](../README.zh-TW.md) · 另請參閱 [`cryptography.md`](./cryptography.zh-TW.md)、[`deployment.md`](./deployment.zh-TW.md)
