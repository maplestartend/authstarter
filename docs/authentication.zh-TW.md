# 身分驗證與 token 生命週期

> 🌐 [English](./authentication.md) · **繁體中文**

> 登入、token、2FA、passkey 與外部登入背後的完整故事，以及在規模化時我會採取的升級路徑。
> ← 返回 [README](../README.zh-TW.md)。

## Token 組合

| | Access token | Refresh token |
|---|---|---|
| 形式 | 自我包含的 **JWT** | 高熵值的 **opaque** 值 |
| 演算法 | **HS256** + `kid` header | 不適用（隨機位元組） |
| 產生方式 | `JsonWebTokenHandler` | `RandomNumberGenerator.GetBytes(64)` → base64url |
| 存活時間 | **15 分鐘**（`Jwt:AccessTokenMinutes`） | **7 天**（`Jwt:RefreshTokenDays`） |
| 伺服器端是否儲存？ | **否**（stateless） | **只儲存其 SHA‑256 hash**（32 位元組） |
| Claim／欄位 | `sub`、`jti`、`role[]`，不含 PII | `Family`、`ExpiresAt`、`RevokedAt`、`ReplacedByTokenHash` |
| 傳送方式 | `Authorization: Bearer <jwt>` | `/auth/refresh` 與 `/auth/logout` 的 request body |

為什麼 refresh token 採用 opaque 值而非第二個 JWT：refresh token 必須能被**立即撤銷**（登出、竊取應變）。stateless 的 JWT 在到期前無法被撤銷，除非搭配伺服器端黑名單，而一旦如此它就不再是 stateless 了。**只儲存 SHA‑256 hash** 代表資料庫外洩時不會直接交給攻擊者可用的 token（它們是 64 位元組的 CSPRNG 輸出；hash 不可逆，且搜尋空間大到無法暴力破解），同時憑既有 token 查詢仍是一次帶索引的相等性探測。

## 登入（第 1 階段）

`POST /api/v1/auth/login`，帶 `{ email, password }`：

1. 查詢使用者（防列舉：未知 email 與錯誤密碼在對外表現上無法區分；即使使用者不存在也會對一個 dummy hash 進行驗證，以拉平時間差）。
2. 以 **Argon2id** 驗證密碼，同時遵守帳號 lockout 與 `RequireConfirmedEmail` 旗標。
3. 若儲存的 hash 比目前的成本目標弱，就在這次成功登入時**透明地 rehash**。
4. 若 2FA **關閉**，直接發出 token 組合。若 2FA **開啟**，回傳一個 MFA challenge（見下文）——此時尚未發出任何真正的 token。

回應是一個 `LoginResponse`：

```jsonc
// 2FA disabled:
{ "requiresTwoFactor": false,
  "tokens": { "accessToken": "...", "accessTokenExpiresAt": "...", "refreshToken": "...",
              "refreshTokenExpiresAt": "...", "tokenType": "Bearer" },
  "twoFactor": null }

// 2FA enabled:
{ "requiresTwoFactor": true, "tokens": null,
  "twoFactor": { "mfaToken": "<short-lived JWT>", "expiresAt": "..." } }
```

## Access token 驗證

JWT bearer scheme 會驗證 **issuer、audience、存活時間與簽章金鑰**，並搭配三項強化選擇：

- **`ClockSkew = TimeSpan.Zero`** —— 預設的 5 分鐘容差會悄悄把到期時間延長最多 5 分鐘；我們把它移除。
- **`ValidAlgorithms = [HS256]`** —— 釘死演算法可同時擋下 `alg:none` 手法與 RS/HS *algorithm‑confusion* 攻擊（攻擊者把公鑰當成 HMAC 密鑰重新簽章）。
- **`MapInboundClaims = false`**、`NameClaimType = "sub"`、`RoleClaimType = "role"` —— claim 完全維持鑄造時的原樣，因此 `sub` 會被逐字讀取，永遠不會被悄悄重新對應成某個舊式 URI claim type。

Controller 只從 token 讀取 user id —— `ApiControllerBase.GetUserId()` 會解析 `sub` —— 且每一個帶有 body 的已驗證命令都會被改寫成 `with { UserId = GetUserId() }`，因此 client 永遠無法用別人的 id 進行操作（防範 IDOR）。

## Refresh：rotation + reuse detection

`POST /api/v1/auth/refresh` 是攸關安全的關鍵路徑：

1. 解碼傳入的 token，對它做 SHA‑256，然後以 hash 查詢。
2. **找不到** → `401 refresh_token.invalid`。
3. **已被撤銷？** → 這是一個已撤銷 token 被重放，也就是竊取的徵兆。**撤銷整個 family**，記錄一筆 warning，並回傳 `401 refresh_token.reused`。
4. **已過期？** → `401 refresh_token.expired`。
5. 以條件式 `UPDATE`（compare‑and‑swap）**原子地 rotate**：

   ```sql
   UPDATE refresh_tokens
      SET "RevokedAt" = now, "ReplacedByTokenHash" = <new-hash>, "UpdatedAt" = now
    WHERE "TokenHash" = <presented-hash> AND "RevokedAt" IS NULL;
   ```

   - 若更新了 **0 列**，代表某個並行請求已經先 rotate 過了（SPA 常見的 double‑submit）→ `409 refresh_token.conflict`，且 family **不會**被撤銷（我們不懲罰良性的競態）。
   - 若更新了 **1 列**，才會接著插入後繼者（相同的 `Family`）。若該插入失敗，結果會是「舊列已撤銷、無後繼者」—— 一次 fail‑safe 的重新登入，絕不會分叉或產生可重放的 token。

```mermaid
sequenceDiagram
    actor A as Attacker
    actor U as Legit user
    participant API
    participant DB
    U->>API: refresh(R1)
    API->>DB: rotate R1 → R2 (CAS)
    API-->>U: R2
    Note over A: A stole R1 earlier and replays it
    A->>API: refresh(R1)
    API->>DB: R1.RevokedAt is set → REUSE
    API->>DB: revoke entire family (R1, R2, ...)
    API-->>A: 401 refresh_token.reused
    Note over U: U's R2 is now dead too → forced re-login (correct: the family is compromised)
```

**family** 把一連串的 rotation 綁在一起：每次登入都會開啟一個新的 family（一個 UUIDv7），而每次 rotation 都沿用相同的 family id。撤銷一個 family 就能用一次基於集合的更新殺掉整條鏈。

**清理。** 一個 `ExpiredRefreshTokenCleanupService`（`BackgroundService` + `PeriodicTimer`，每小時一次）會用 `ExecuteDeleteAsync` **只刪除已過期**的列。已撤銷但尚未過期的列會刻意保留，好讓 reuse detection 對它們仍然有效。

## 登出

`POST /api/v1/auth/logout` 會撤銷傳入的 refresh token（冪等 → `204`）。密碼重設還會額外呼叫 `RevokeAllForUserAsync`，殺掉該使用者的每一個 session。

## TOTP 二階段驗證

當使用者啟用 2FA，登入會拆成兩個階段。巧妙之處在於**為什麼第 1 階段的 token 是安全的**：

- MFA「pending」token 是一個位於**獨立 audience** 上的 JWT —— `"{Jwt:Audience}.2fa"` —— 並攜帶一個 `purpose=mfa_pending` claim。bearer scheme 只接受基底 audience，因此這個 token **無法觸及任何 `[Authorize]` 端點**。這種結構性的拆分（audience + purpose）就是防範 2FA 繞過的防線，並由一個 E2E 測試驗證，確認「MFA token 被當成 access token 使用 → 401」。
- 它是**短命的**（`Jwt:TwoFactorTokenMinutes`，預設 5 分鐘），並在**服務內部**驗證（`ValidateTwoFactorTokenAsync`）—— 同樣釘死 HS256 與 `ClockSkew=Zero`。

第 2 階段（`POST /auth/login/2fa`）以 MFA token + 一組 TOTP code（或一組單次使用的 recovery code）換取真正的 token 組合。註冊流程（`/auth/2fa/enroll` → `/enroll/confirm`）會回傳一次性的 recovery code；第二因子失敗會計入 lockout，成功則會清除它。

## Passkey／WebAuthn

.NET 10 內建 passkey 支援。AuthStarter 使用的是**低階的**、僅供驗證的 API（`PerformPasskeyAttestationAsync` / `PerformPasskeyAssertionAsync`），而非 `PasskeySignInAsync`，如此便能在**不植入 Identity 登入 cookie** 的情況下驗證憑證，接著簽發**我們自己的 JWT** —— 讓 passkey 與其餘的 token 模型保持一致。

- 註冊（`/auth/passkeys/register/begin` → `/register/complete`）需要一個已驗證的 session；登入（`/auth/passkeys/login/begin` → `/login/complete`）則是匿名的，且具防列舉性（未知 email 仍會回傳有效的 options）。
- 憑證的 sign‑count 會在每次 assertion 時透過 `AddOrUpdatePasskeyAsync` 更新（防重放）。
- Passkey 被視為**強／主要**驗證方式 —— passkey 登入後**沒有**額外的 2FA 步驟（依循 WebAuthn 模型：authenticator 已經完成了 user verification）。
- 註冊 Identity cookie scheme（`AddIdentityCookies`）**只是**為了讓 passkey challenge 能在 begin/complete 之間被暫存到 `TwoFactorUserIdScheme` cookie 中 —— **預設 scheme 仍維持 JWT bearer**。
- 透過 Identity **schema v3** 的 `AspNetUserPasskeys` 表持久化（migration `AddPasskeys`）。

## Google OIDC 外部登入（選用）

由設定把關：若 `Authentication:Google:ClientId`／`ClientSecret` 未設定，該 scheme 不會被註冊，且兩個端點都會回傳 **404**。啟用後：

- `GET /auth/external/google/start` 會向 Google 發出一個 `Challenge`；`google/callback` 讀取外部身分、執行 **find‑or‑create**，並且 —— 一如 passkey —— **自行簽發我們的 JWT，而非植入 Identity cookie**。
- 專案擁有者鎖定了兩項安全選擇：
  1. **2FA 仍然強制執行。** 若被連結的帳號開啟了 2FA，callback 會回傳一個 MFA challenge —— Google 登入無法繞過第二因子。
  2. **只有已驗證的 email**（來自 Google 的 `email_verified=true`）才能連結到或建立帳號。
- callback 回傳的 JSON `LoginResponse` 與密碼登入相同（token 的交付方式在所有登入方法間都一致）。
- OAuth middleware 的失敗（拒絕同意、state/correlation cookie 過期、code‑exchange 失敗）會被重導回 callback，並以**通用的 401** 而非 500 呈現，藉此維持防列舉的整體策略。

### 帳號連結威脅說明

一個已知的殘餘風險（已在程式碼中記載）：攻擊者若用受害者的 email 加上一個已知密碼**預先註冊一個未確認的本地帳號**，可能在受害者連結 Google 之後最終共享該帳號。緩解方式是：真正的擁有者一旦察覺，就重設密碼（這會撤銷所有 session）並把攻擊者踢出。這是標準的「未驗證預先註冊」取捨；把它記載下來也是答案的一部分。

## 供瀏覽器使用的 token 交付 —— BFF／一次性 code

這個範本會在**回應 body** 中回傳 token，對行動 App 以及把 access token 保存在記憶體中的 SPA 而言，這既正確又簡單。對瀏覽器 SPA 來說，依目前 IETF 的指引，最安全的姿態是 **Backend‑for‑Frontend（BFF）**：

- 瀏覽器永遠看不到 refresh token。一個小型的伺服器端 BFF 把它保存在一個 **`HttpOnly` + `Secure` + `SameSite`** cookie 中並代理 API 呼叫，或
- API 帶著一個**一次性授權 code** 重導回 SPA，SPA 隨即（server‑to‑server）以它換取 token，因此 token 永遠不會出現在瀏覽器可能外洩的 URL 中。

改用 cookie 交付還會把 CORS 姿態切換成 `AllowCredentials` + 一份明確的來源允許清單（目前程式碼刻意**不**啟用 credentials，因為 token 是透過 `Authorization` header 傳送的）。這是一個刻意保留的擴充點，而非缺口 —— 相關的接縫都已就位。

## HS256 → RS256／ES256 + JWKS（規模化的故事）

**對於一個單一、自我包含、既簽發又驗證自己 token 的 API 而言，HS256 是正確的選擇**：一個對稱密鑰、最簡單的設定，而且演算法已被釘死，因此不構成降級風險。

一旦有**第二個服務**需要驗證這些 token，共享的 HMAC 密鑰就變成一種負擔（每個 validator 也都能*鑄造* token）。這個升級之所以乾淨俐落，是因為接縫早已存在：

1. 把簽發切換成 **RS256/ES256**，私鑰只由 issuer 持有。
2. 在一個 **JWKS** 端點（`/.well-known/jwks.json`）發布公鑰。
3. Validator 抓取並快取 JWKS，然後以公鑰驗證 —— 它們再也無法偽造 token。
4. **`kid` header 早已被發出**，因此金鑰輪替只是「發布一把新金鑰、開始用它的 `kid` 簽章、待舊 token 到期後淘汰舊金鑰」。

這是一項設定 + 金鑰管理的變更，而非重寫 —— 而這正是從第一天起就透過帶有 `kid` 的 `IJwtTokenService` port 來鑄造 token 的整個重點。

← 返回 [README](../README.zh-TW.md) · 另見 [`cryptography.md`](./cryptography.zh-TW.md)、[`api.md`](./api.zh-TW.md)
