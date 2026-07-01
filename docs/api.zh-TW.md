# API reference

> 🌐 [English](./api.md) · **繁體中文**

> 涵蓋每一個端點、RFC 9457 錯誤模型，以及一份可直接複製貼上的端對端流程。
> ← 返回 [README](../README.zh-TW.md)。即時、互動式的文件位於 `/scalar/v1`（僅限 Development 環境）。

## 慣例

- **Base path 與版本化** — 所有路由都位於 **`/api/v1`** 之下（透過 `Asp.Versioning` 的 URL-segment versioning）。
  回應會帶有 `api-supported-versions` 標頭。對**未定義版本**（例如 `/api/v2/...`）發出的請求
  不會匹配任何路由 → **404**。
- **Content type** — `application/json`。enum 會序列化為**名稱字串**（例如 `NoteCategory` = `"Personal"`）。
- **Auth** — 對於 `[Authorize]` 端點需帶 `Authorization: Bearer <access JWT>`。
- **Rate limiting** — auth 家族的 controller（`auth`、`auth/2fa`、`auth/passkeys`、`auth/external`）會套用
  以 IP 為單位的固定視窗限制（預設 **10 requests / 60 s**）；超過即回傳 **429** 並帶上 `Retry-After` 標頭。
  `notes` 與 `users` 端點不做 rate limiting（這是一個刻意留白、有文件記載的擴充點）。
- **Errors** — 每一個錯誤都是 RFC 9457 `application/problem+json`（見[錯誤模型](#錯誤模型-rfc-9457)）。

## 端點參考

`A` = 匿名（anonymous），`B` = bearer（JWT），`RL` = 套用 auth rate limit。

### Auth — `/api/v1/auth`  *(A, RL)*

| Method | Path | 用途 | Success | Notable errors |
|---|---|---|---|---|
| POST | `/register` | 建立帳號；寄出確認信 | 200 (neutral) | 400 |
| POST | `/login` | 第一階段登入 | 200 `LoginResponse` | 401, 400 |
| POST | `/login/2fa` | 第二階段登入（MFA token + 驗證碼） | 200 token pair | 401, 400 |
| POST | `/refresh` | 輪替 refresh token | 200 token pair | 401, **409**, 400 |
| POST | `/logout` | 撤銷 refresh token（idempotent） | **204** | 400 |
| POST | `/confirm-email` | 透過信中的 `userId` + token 進行確認 | 200 | 400 |
| POST | `/resend-confirmation` | 重寄確認信（neutral） | 200 | 400 |
| POST | `/forgot-password` | 開始重設密碼（neutral） | 200 | 400 |
| POST | `/reset-password` | 透過 token 設定新密碼；撤銷所有 session | 200 | 400 |

不論 email 是否存在，register / resend / forgot 都一律回傳**相同的 neutral 200**
（反 enumeration）。登入失敗則回傳一個**通用的 401**。

### Two-factor — `/api/v1/auth/2fa`  *(B, RL)*

| Method | Path | 用途 | Success | Notable errors |
|---|---|---|---|---|
| GET | `/status` | 是否已啟用？剩餘的 recovery code 數量 | 200 | — |
| POST | `/enroll` | 開始註冊（secret + otpauth URI） | 200 | **409**（已啟用） |
| POST | `/enroll/confirm` | 確認 TOTP → 啟用，並回傳 recovery code | 200 | 400, 409 |
| POST | `/disable` | 停用（需要有效的 TOTP／recovery code） | 200 | 400, 401 |
| POST | `/recovery-codes` | 重新產生 code（使舊的失效） | 200 | 400, 401, 409 |

`userId` 一律取自 token 的 `sub`；請求 body 中若帶有 `UserId`，會在 server 端被覆寫。

### Passkeys — `/api/v1/auth/passkeys`  *(B，另有註記者除外，RL)*

| Method | Path | Auth | 用途 | Success | Notable errors |
|---|---|---|---|---|---|
| POST | `/register/begin` | B | WebAuthn 建立選項（creation options） | 200 (JSON) | 404 |
| POST | `/register/complete` | B | 提交 attestation | 200 | 400 |
| POST | `/login/begin` | **A** | WebAuthn 請求選項（request options，反 enum） | 200 (JSON) | — |
| POST | `/login/complete` | **A** | 提交 assertion → token pair | 200 token pair | 401, 400 |
| GET | `/` | B | 列出此使用者的 passkey | 200 | — |
| PUT | `/{credentialId}/name` | B | 重新命名一個 passkey | 200 | 400, 404 |
| DELETE | `/{credentialId}` | B | 移除一個 passkey（idempotent） | 200 | — |

### External login（Google） — `/api/v1/auth/external`  *(A, RL — 受設定控管)*

| Method | Path | 用途 | Success | Notable errors |
|---|---|---|---|---|
| GET | `/google/start` | 重導至 Google 同意畫面 | **302** | 404（若 Google 停用） |
| GET | `/google/callback` | find-or-create + 發放 token／MFA challenge | 200 `LoginResponse` | 401, 409, 404 |

### Secure notes — `/api/v1/notes`  *(B)*

| Method | Path | 用途 | Success | Notable errors |
|---|---|---|---|---|
| POST | `/` | 建立筆記（content 在儲存時以 AES-GCM 加密） | **201** + `Location` | 400, 401 |
| GET | `/{id}` | 取得單筆（已解密）；非擁有者 → 404 | 200 `NoteResponse` | 401, 404 |
| GET | `/` | 列出自己的筆記，keyset paging（`cursor`、`limit` 1-100） | 200 `KeysetPage` | 400, 401 |

取用一筆不屬於你的筆記，會回傳與筆記不存在時**完全相同的 `404 note.not_found`** — 存在與否永遠不會外洩
（刻意不用 403），由一個 resource-based authorization handler 強制執行。

### Users — `/api/v1/users`  *(B)*

| Method | Path | 用途 | Success | Notable errors |
|---|---|---|---|---|
| GET | `/me` | 自己的個人資料（PII 已解密） | 200 `MyProfileResponse` | 401, 404 |
| PUT | `/me` | 更新自己的個人資料（full-replace；PII 加密） | **204** | 400, 401, 404, **409** |
| GET | `/` | **僅限 admin** — 列出使用者，keyset paging，可選用 `fullName` blind-index 過濾 | 200 `KeysetPage` | 400, 401, **403** |

`PUT /me` 採 full-replace 語意（未提供的欄位會被清空）。`GET /` 需要 `Admin` 角色（`AdminOnly`
policy → 否則回 403）。

### Health — *(A，不做版本化)*

| Method | Path | 用途 |
|---|---|---|
| GET | `/health/live` | liveness — 程序存活即可，不執行任何檢查 |
| GET | `/health/ready` | readiness — 驗證 PostgreSQL 連線 |

## 錯誤模型（RFC 9457）

錯誤都是 `application/problem+json`。網域層的 `ErrorOr` 結果會透過 `ApiControllerBase` 對應到狀態碼：
`Validation → 400`、`Unauthorized → 401`、`Forbidden → 403`、`NotFound → 404`、`Conflict → 409`，其餘為 `500`。
驗證失敗（來自 FluentValidation，經由全域的 `ValidationFilter`，在 handler 執行**之前**）會回傳
`ValidationProblemDetails`。每一個 problem 都會加上 `traceId` 與 `correlationId`：

```jsonc
{
  "type": "https://developer.mozilla.org/en-US/docs/Web/HTTP/Status/409",
  "title": "Refresh token was already rotated by a concurrent request.",
  "status": 409,
  "instance": "/api/v1/auth/refresh",
  "traceId": "00-1f2e...-01",
  "correlationId": "9a7c4f1e2b8d4a..."
}
```

未處理的例外會由 `GlobalExceptionHandler` 攔截，並回傳一個通用的 `500` — 例外訊息
與 stack trace 只會留在 server logs，永遠不會出現在回應中。

## 端對端流程（curl）

```bash
BASE=http://localhost:8080/api/v1

# 1) 註冊（一律回傳 neutral 200）
curl -s -X POST $BASE/auth/register -H 'Content-Type: application/json' \
  -d '{"email":"alice@example.com","password":"correct horse battery staple"}'

# 2) 確認 email — 在 dev 環境中，連結會被寫入 API logs（LoggingEmailTransport）：
#    docker compose logs api | grep confirm-email   → 將 userId+token POST 到 /auth/confirm-email

# 3) 登入 → token pair（假設 2FA 未開啟）
TOKENS=$(curl -s -X POST $BASE/auth/login -H 'Content-Type: application/json' \
  -d '{"email":"alice@example.com","password":"correct horse battery staple"}')
ACCESS=$(echo "$TOKENS"  | jq -r '.tokens.accessToken')
REFRESH=$(echo "$TOKENS" | jq -r '.tokens.refreshToken')

# 4) 呼叫一個受保護的端點
curl -s $BASE/users/me -H "Authorization: Bearer $ACCESS"

# 5) 建立一筆加密的筆記
curl -s -X POST $BASE/notes -H "Authorization: Bearer $ACCESS" -H 'Content-Type: application/json' \
  -d '{"title":"My secret","content":"hunter2","category":"Personal","tags":["demo"]}'

# 6) 輪替 refresh token
curl -s -X POST $BASE/auth/refresh -H 'Content-Type: application/json' \
  -d "{\"refreshToken\":\"$REFRESH\"}"

# 7) 重放「舊的」refresh token → reuse 偵測會撤銷整個 family（401 refresh_token.reused）
curl -s -X POST $BASE/auth/refresh -H 'Content-Type: application/json' \
  -d "{\"refreshToken\":\"$REFRESH\"}"

# 8) 登出（idempotent 204）
curl -s -o /dev/null -w '%{http_code}\n' -X POST $BASE/auth/logout \
  -H 'Content-Type: application/json' -d "{\"refreshToken\":\"$REFRESH\"}"
```

> 在 Development 環境中，rate limit 可能會中斷腳本化的流程；整合測試會把
> `RateLimiting__Auth__PermitLimit` 調高到一個很大的值以進行功能性測試，並另外單獨驗證 `429`。

← 返回 [README](../README.zh-TW.md) · 另見 [`authentication.md`](./authentication.zh-TW.md)
