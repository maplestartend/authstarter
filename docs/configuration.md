# Configuration & secret/PII hygiene

> 🌐 **English** · [繁體中文](./configuration.zh-TW.md)

> Every configuration key, where secrets come from, and what fails fast.
> ← back to the [README](../README.md).

## How configuration is loaded

The default ASP.NET Core chain applies: `appsettings.json` → `appsettings.{Environment}.json` → **user‑secrets**
(Development) → **environment variables** → command‑line. Environment variables use the standard `__` →
`:` mapping (e.g. `Crypto__Keys__k1` binds `Crypto:Keys:k1`).

Two principles run through the whole config surface:

1. **Only non‑secret tuning lives in `appsettings.json`.** Every secret is injected from the environment /
   user‑secrets / KMS — never committed.
2. **Misconfiguration fails fast.** Options are bound with `ValidateOnStart` (or, for crypto, forced by a startup
   hosted service), so a bad value aborts boot instead of surfacing as a runtime 500.

> This app reads its OpenTelemetry settings from the `Observability__*` keys, **not** the standard `OTEL_*` SDK
> environment variables — consistent with the `__` convention used everywhere else.

## Key reference

Legend: **🔒 = secret** (never commit); *dev‑only* = a development escape hatch that is off in production.

### `Jwt`

| Key (`__` form) | 🔒 | Default | Validation |
|---|:-:|---|---|
| `Jwt__Issuer` | | `https://authstarter.local` | required, non‑blank |
| `Jwt__Audience` | | `authstarter.api` | required, non‑blank |
| `Jwt__SigningKey` | 🔒 | — | base64 decoding to **≥ 32 bytes** (HS256); **prod‑required** |
| `Jwt__KeyId` | | `hs256-1` | required, non‑blank (written as `kid`) |
| `Jwt__AccessTokenMinutes` | | `15` | range 1–1440 |
| `Jwt__RefreshTokenDays` | | `7` | range 1–365 |
| `Jwt__TwoFactorTokenMinutes` | | `5` | range 1–60 |
| `Jwt__AllowEphemeralDevelopmentKey` | | `false` (`true` in dev) | *dev‑only* |

If `SigningKey` is blank **and** the dev flag is on, a 32‑byte in‑memory HS256 key is generated at the **options
layer** (so the issuer and the validator share it) and a warning is logged. Tokens are invalid after a restart.

### `Crypto`

| Key (`__` form) | 🔒 | Default | Validation |
|---|:-:|---|---|
| `Crypto__ActiveKeyId` | | `k1` | must exist in `Crypto:Keys` |
| `Crypto__Keys__<id>` | 🔒 | — | each base64 → **exactly 32 bytes** (AES‑256); **prod‑required** |
| `Crypto__BlindIndexKey` | 🔒 | — | base64 HMAC‑SHA256 key, **independent** of the DEKs; **prod‑required** |
| `Crypto__PasswordPepper` | 🔒 | empty | optional base64 (≥ 16 bytes) Argon2 pepper |
| `Crypto__AllowEphemeralDevelopmentKeys` | | `false` (`true` in dev) | *dev‑only* |
| `Crypto__PasswordHashing__MemorySizeKib` | | `65536` (64 MiB) | Argon2 cost |
| `Crypto__PasswordHashing__Iterations` | | `3` | Argon2 cost |
| `Crypto__PasswordHashing__DegreeOfParallelism` | | `1` | Argon2 cost |
| `Crypto__PasswordHashing__SaltSizeBytes` | | `16` | |
| `Crypto__PasswordHashing__HashSizeBytes` | | `32` | |

With the dev flag on, missing keys are replaced with ephemeral in‑memory keys (warned: *data encrypted now cannot be
decrypted after a restart*). With it off (production), missing/invalid keys abort startup.

### `Email` and `App`

| Key (`__` form) | 🔒 | Default | Validation |
|---|:-:|---|---|
| `Email__Provider` | | `Smtp` (`Logging` in dev) | **`Logging` is rejected outside Development** (would log reset tokens) |
| `Email__FromAddress` | | `no-reply@authstarter.local` | required, valid email |
| `Email__FromName` | | `AuthStarter` | |
| `Email__Smtp__Host` | | — | **required when `Provider=Smtp`** |
| `Email__Smtp__Port` | | `587` | range 1–65535 |
| `Email__Smtp__UseStartTls` | | `true` | |
| `Email__Smtp__UserName` | | — | |
| `Email__Smtp__Password` | 🔒 | — | secret |
| `Email__Smtp__TimeoutSeconds` | | `10` | range 1–300 — timeout for **each network operation** in the SMTP conversation (connect, each read/write; a send spans several round-trips, so the worst-case total is a small multiple). MailKit's own default is ~120s per operation — this cap keeps a black-holed SMTP egress from stalling the background dispatcher that long per email |
| `Email__PerRecipientCooldownSeconds` | | `60` | range 0–3600 (`0` disables) — a second email of the **same purpose** (confirmation and reset are throttled independently) to the same recipient within the window is **silently skipped** (endpoints still return the neutral success, preserving anti-enumeration). Anti-mail-bombing / free-quota protection for public demos; in-memory, per instance |
| `Email__QueueCapacity` | | `100` | range 1–10000 — bound of the background send queue (emails are sent by a hosted dispatcher, not inline in the request; a full queue drops the email with a Warning). The queue is in-memory: emails not yet sent are lost on shutdown (no persistent outbox) |
| `App__PublicBaseUrl` | | `https://authstarter.local` (dev: `http://localhost:5080`) | required, absolute http/https URL |
| `App__EmailConfirmationPath` | | `/confirm-email` | |
| `App__PasswordResetPath` | | `/reset-password` | |

### Cross‑cutting

| Key (`__` form) | 🔒 | Default | Validation |
|---|:-:|---|---|
| `RateLimiting__Auth__PermitLimit` | | `10` | ≥ 1 |
| `RateLimiting__Auth__WindowSeconds` | | `60` | ≥ 1 |
| `RateLimiting__Auth__QueueLimit` | | `0` | ≥ 0 |
| `RefreshTokenCleanup__Enabled` | | `true` | |
| `RefreshTokenCleanup__Interval` | | `01:00:00` | must be **> 0** when enabled |
| `Cors__AllowedOrigins__<n>` | | `[]` (**empty = deny all cross‑origin**) | absolute http/https authority, no path/query/fragment |
| `ForwardedHeaders__KnownProxies__<n>` | | `[]` | valid IP; blanks skipped |
| `ForwardedHeaders__KnownNetworks__<n>` | | `[]` | valid CIDR; blanks skipped |
| `ForwardedHeaders__ForwardLimit` | | `1` | |
| `Observability__ServiceName` | | `AuthStarter` | |
| `Observability__OtlpEndpoint` | | `""` (empty = instrument, don't export) | absolute URI when set |
| `Passkey__ServerDomain` | | `""` (empty = infer RP ID from host header) | set explicitly in prod |
| `Authentication__Google__ClientId` | | — | both must be set to enable Google login |
| `Authentication__Google__ClientSecret` | 🔒 | — | secret |
| `ConnectionStrings__Postgres` | 🔒 | dev only (committed placeholder) | required |
| `Docs__Enabled` | | `false` | opt‑in: expose OpenAPI + Scalar outside Development (public demos) |
| `Demo__SeedUser__Enabled` | | `false` | opt‑in: seed a confirmed demo account at startup (idempotent) |
| `Demo__SeedUser__Email` | | — | **required when enabled** |
| `Demo__SeedUser__Password` | 🔒 | — | **required when enabled**; must satisfy the Identity password policy (≥ 12 chars) |
| `Demo__Ui__Enabled` | | `false` (`true` in Development) | opt‑in: serve the same‑origin demo UI (`wwwroot/`) at `/` — off = no static‑file middleware at all |
| `DataProtection__PersistKeysToDatabase` | | `false` | opt‑in: persist the key ring to the `DataProtectionKeys` table |

CORS and ForwardedHeaders **never enable an "allow all" mode**: an empty CORS list denies all cross‑origin (never
`AllowAnyOrigin`), and ForwardedHeaders only **adds** trusted proxies/networks on top of the loopback default
(it never clears them, so `X-Forwarded-For` — the rate‑limit partition key — can't be spoofed by untrusted clients).
CORS credentials are intentionally **not** enabled (tokens travel in the `Authorization` header, not cookies).

## What fails fast in production

Startup aborts (rather than serving) when any of these is missing or invalid: the JWT signing key (absent / not
base64 / < 32 bytes), the AES DEKs or the blind‑index key (absent / wrong length) or an `ActiveKeyId` not present in
`Keys`, `Email:Provider=Smtp` with an empty host, **`Email:Provider=Logging` outside Development**, an invalid
`App:PublicBaseUrl`, an out‑of‑range SMTP port / SMTP timeout / email cooldown / email queue capacity / token lifetime / rate‑limit value, `RefreshTokenCleanup:Interval ≤ 0` while
enabled, an enabled `Demo:SeedUser` with a blank email/password (or a password the Identity policy rejects),
or an invalid CORS origin / proxy IP / CIDR / OTLP endpoint.

The two dev‑only flags (`Jwt:AllowEphemeralDevelopmentKey`, `Crypto:AllowEphemeralDevelopmentKeys`) are `false` by
default and `true` only in `appsettings.Development.json`. They let the app boot **without secrets** by generating
ephemeral in‑memory keys — always with a logged warning, and never in production.

## Secret hygiene

- **Where secrets live:** Development → user‑secrets / `.env` (gitignored). Production → environment variables +
  a secrets manager / KMS. `appsettings.json` holds non‑secret tuning only; every secret key is omitted there.
- **Envelope / KEK:** in production the AES DEKs are wrapped by a KEK that never leaves the KMS, so rotating the KEK
  only re‑wraps the DEKs — no bulk re‑encryption.
- **VCS:** `.gitignore` ignores `.env`, `*.env`, `secrets.json`, `appsettings.*.local.json` while whitelisting the
  committed `.env.example` template (with `REPLACE_WITH_…` placeholders). CI runs **gitleaks**, whose `.gitleaks.toml`
  allowlists only the example‑file placeholders so they don't false‑trip the scan. Any secret accidentally committed
  must be **rotated** — git history is forever.

> Note: `appsettings.Development.json` *does* contain a dev PostgreSQL connection string with the placeholder
> password `change-me-in-real-life`. It is a development‑only placeholder (gitleaks‑allowlisted), not a real
> credential — production reads the connection string from the environment.

## PII hygiene

- Encrypted PII columns (`SecureNote.Content`, `AppUser.FullName`/`DateOfBirth`) are AES‑256‑GCM ciphertext in the
  database — the DB only ever sees opaque `bytea`. Searchable PII (full name) additionally has an HMAC **blind
  index** so admins can do exact lookups without the plaintext.
- **No PII in JWTs** — access tokens carry only `sub`, `jti`, `role`.
- **No secrets in logs** — Serilog's request logging records method/path/status/elapsed and three non‑secret context
  fields; `Authorization`/`Cookie`/`Set-Cookie` are never logged.

← back to the [README](../README.md) · see also [`cryptography.md`](./cryptography.md), [`deployment.md`](./deployment.md)
