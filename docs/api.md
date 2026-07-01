# API reference

> 🌐 **English** · [繁體中文](./api.zh-TW.md)

> Every endpoint, the RFC 9457 error model, and a copy‑pasteable end‑to‑end flow.
> ← back to the [README](../README.md). Live, interactive docs are at `/scalar/v1` (Development only).

## Conventions

- **Base path & versioning** — all routes live under **`/api/v1`** (URL‑segment versioning via `Asp.Versioning`).
  Responses carry an `api-supported-versions` header. A request to an **undefined version** (e.g. `/api/v2/...`)
  matches no route → **404**.
- **Content type** — `application/json`. Enums are serialized as **name strings** (e.g. `NoteCategory` = `"Personal"`).
- **Auth** — `Authorization: Bearer <access JWT>` for `[Authorize]` endpoints.
- **Rate limiting** — the auth‑family controllers (`auth`, `auth/2fa`, `auth/passkeys`, `auth/external`) enforce a
  per‑IP fixed window (default **10 requests / 60 s**); exceeding it returns **429** with a `Retry-After` header.
  The `notes` and `users` endpoints are not rate‑limited (a documented extension point).
- **Errors** — every error is RFC 9457 `application/problem+json` (see [error model](#error-model)).

## Endpoint reference

`A` = anonymous, `B` = bearer (JWT), `RL` = auth rate limit applies.

### Auth — `/api/v1/auth`  *(A, RL)*

| Method | Path | Purpose | Success | Notable errors |
|---|---|---|---|---|
| POST | `/register` | create account; sends confirmation email | 200 (neutral) | 400 |
| POST | `/login` | stage‑1 login | 200 `LoginResponse` | 401, 400 |
| POST | `/login/2fa` | stage‑2 login (MFA token + code) | 200 token pair | 401, 400 |
| POST | `/refresh` | rotate refresh token | 200 token pair | 401, **409**, 400 |
| POST | `/logout` | revoke refresh token (idempotent) | **204** | 400 |
| POST | `/confirm-email` | confirm via emailed `userId` + token | 200 | 400 |
| POST | `/resend-confirmation` | resend confirmation (neutral) | 200 | 400 |
| POST | `/forgot-password` | start reset (neutral) | 200 | 400 |
| POST | `/reset-password` | set new password via token; revokes all sessions | 200 | 400 |

Register / resend / forgot always return the **same neutral 200** regardless of whether the email exists
(anti‑enumeration). Login failures return one **generic 401**.

### Two‑factor — `/api/v1/auth/2fa`  *(B, RL)*

| Method | Path | Purpose | Success | Notable errors |
|---|---|---|---|---|
| GET | `/status` | enabled? remaining recovery codes | 200 | — |
| POST | `/enroll` | begin enrollment (secret + otpauth URI) | 200 | **409** (already enabled) |
| POST | `/enroll/confirm` | confirm TOTP → enable, return recovery codes | 200 | 400, 409 |
| POST | `/disable` | disable (needs valid TOTP/recovery code) | 200 | 400, 401 |
| POST | `/recovery-codes` | regenerate codes (invalidates old) | 200 | 400, 401, 409 |

`userId` is always taken from the token's `sub`; request bodies that carry a `UserId` are overwritten server‑side.

### Passkeys — `/api/v1/auth/passkeys`  *(B except where noted, RL)*

| Method | Path | Auth | Purpose | Success | Notable errors |
|---|---|---|---|---|---|
| POST | `/register/begin` | B | WebAuthn creation options | 200 (JSON) | 404 |
| POST | `/register/complete` | B | submit attestation | 200 | 400 |
| POST | `/login/begin` | **A** | WebAuthn request options (anti‑enum) | 200 (JSON) | — |
| POST | `/login/complete` | **A** | submit assertion → token pair | 200 token pair | 401, 400 |
| GET | `/` | B | list this user's passkeys | 200 | — |
| PUT | `/{credentialId}/name` | B | rename a passkey | 200 | 400, 404 |
| DELETE | `/{credentialId}` | B | remove a passkey (idempotent) | 200 | — |

### External login (Google) — `/api/v1/auth/external`  *(A, RL — config‑gated)*

| Method | Path | Purpose | Success | Notable errors |
|---|---|---|---|---|
| GET | `/google/start` | redirect to Google consent | **302** | 404 (if Google disabled) |
| GET | `/google/callback` | find‑or‑create + issue tokens / MFA challenge | 200 `LoginResponse` | 401, 409, 404 |

### Secure notes — `/api/v1/notes`  *(B)*

| Method | Path | Purpose | Success | Notable errors |
|---|---|---|---|---|
| POST | `/` | create note (content AES‑GCM encrypted at rest) | **201** + `Location` | 400, 401 |
| GET | `/{id}` | get one (decrypted); non‑owner → 404 | 200 `NoteResponse` | 401, 404 |
| GET | `/` | list own notes, keyset paging (`cursor`, `limit` 1‑100) | 200 `KeysetPage` | 400, 401 |

Getting a note you don't own returns the **same `404 note.not_found`** as a missing note — existence is never leaked
(deliberately not 403), enforced by a resource‑based authorization handler.

### Users — `/api/v1/users`  *(B)*

| Method | Path | Purpose | Success | Notable errors |
|---|---|---|---|---|
| GET | `/me` | own profile (PII decrypted) | 200 `MyProfileResponse` | 401, 404 |
| PUT | `/me` | update own profile (full‑replace; PII encrypted) | **204** | 400, 401, 404, **409** |
| GET | `/` | **admin only** — list users, keyset paging, optional `fullName` blind‑index filter | 200 `KeysetPage` | 400, 401, **403** |

`PUT /me` uses full‑replace semantics (omitted fields are cleared). `GET /` requires the `Admin` role (`AdminOnly`
policy → 403 otherwise).

### Health — *(A, not versioned)*

| Method | Path | Purpose |
|---|---|---|
| GET | `/health/live` | liveness — process up, runs no checks |
| GET | `/health/ready` | readiness — verifies PostgreSQL connectivity |

## Error model (RFC 9457)

Errors are `application/problem+json`. Domain `ErrorOr` results map to status codes via `ApiControllerBase`:
`Validation → 400`, `Unauthorized → 401`, `Forbidden → 403`, `NotFound → 404`, `Conflict → 409`, otherwise `500`.
Validation failures (from FluentValidation, via the global `ValidationFilter`, *before* the handler runs) return
`ValidationProblemDetails`. Every problem is enriched with `traceId` and `correlationId`:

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

Unhandled exceptions are caught by `GlobalExceptionHandler` and returned as a generic `500` — the exception message
and stack trace stay in the server logs, never in the response.

## End‑to‑end flow (curl)

```bash
BASE=http://localhost:8080/api/v1

# 1) Register (always neutral 200)
curl -s -X POST $BASE/auth/register -H 'Content-Type: application/json' \
  -d '{"email":"alice@example.com","password":"correct horse battery staple"}'

# 2) Confirm email — in dev the link is written to the API logs (LoggingEmailTransport):
#    docker compose logs api | grep confirm-email   → POST the userId+token to /auth/confirm-email

# 3) Login → token pair (assuming 2FA off)
TOKENS=$(curl -s -X POST $BASE/auth/login -H 'Content-Type: application/json' \
  -d '{"email":"alice@example.com","password":"correct horse battery staple"}')
ACCESS=$(echo "$TOKENS"  | jq -r '.tokens.accessToken')
REFRESH=$(echo "$TOKENS" | jq -r '.tokens.refreshToken')

# 4) Call a protected endpoint
curl -s $BASE/users/me -H "Authorization: Bearer $ACCESS"

# 5) Create an encrypted note
curl -s -X POST $BASE/notes -H "Authorization: Bearer $ACCESS" -H 'Content-Type: application/json' \
  -d '{"title":"My secret","content":"hunter2","category":"Personal","tags":["demo"]}'

# 6) Rotate the refresh token
curl -s -X POST $BASE/auth/refresh -H 'Content-Type: application/json' \
  -d "{\"refreshToken\":\"$REFRESH\"}"

# 7) Replay the OLD refresh token → reuse detection revokes the whole family (401 refresh_token.reused)
curl -s -X POST $BASE/auth/refresh -H 'Content-Type: application/json' \
  -d "{\"refreshToken\":\"$REFRESH\"}"

# 8) Logout (idempotent 204)
curl -s -o /dev/null -w '%{http_code}\n' -X POST $BASE/auth/logout \
  -H 'Content-Type: application/json' -d "{\"refreshToken\":\"$REFRESH\"}"
```

> In Development the rate limit can interrupt scripted flows; the integration tests raise
> `RateLimiting__Auth__PermitLimit` to a high value for functional runs and verify the `429` separately.

← back to the [README](../README.md) · see also [`authentication.md`](./authentication.md)
