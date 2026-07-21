# Deploying a public demo on Render (free tier)

> 🌐 **English** · [繁體中文](./deployment-render.zh-TW.md)

> Step-by-step guide to running AuthStarter as a **public, shareable demo** on
> [Render](https://render.com)'s free tier, with a free [Neon](https://neon.tech) PostgreSQL and a free
> SMTP provider. The blueprint lives in [`render.yaml`](../render.yaml).
> ← back to the [README](../README.md) · production-grade operations → [`deployment.md`](./deployment.md).

## What you end up with

| What | Where |
|---|---|
| API | `https://<service>.onrender.com` |
| **Demo UI** — same-origin console (via `Demo__Ui__Enabled=true`) | `https://<service>.onrender.com/` |
| **Scalar** API explorer (via `Docs__Enabled=true`) | `https://<service>.onrender.com/scalar/v1` |
| OpenAPI 3.1 document | `https://<service>.onrender.com/openapi/v1.json` |
| Health probes | `/health/live` · `/health/ready` |
| Demo login (via `Demo__SeedUser__*`) | the email/password you configure |

> ⚠️ **Free-tier trade-offs, accepted on purpose:** the web service **spins down after ~15 min of
> inactivity** (first request then takes up to ~1 min — warn your visitors), Neon's free compute also
> auto-suspends (adds a few seconds), and the instance has **512 MB RAM** (we lower the Argon2id cost to
> fit — see below). None of this changes the code paths being demonstrated.

## 0. Prerequisites

- A GitHub fork/clone of this repo that Render can access.
- Accounts: [Render](https://render.com), [Neon](https://neon.tech), and one of
  [Resend](https://resend.com) / [Brevo](https://www.brevo.com) (free SMTP).
- `openssl` locally (Git Bash on Windows works) to generate secrets.

## 1. Free PostgreSQL — Neon

Render's own free Postgres expires after 30 days; Neon's free tier doesn't, so we use Neon.

1. Create a Neon project (pick a region close to your Render region).
2. Copy the connection details and build an **ADO.NET / Npgsql** connection string — Neon shows a URL
   (`postgres://…`), but the app expects key/value form, and **TLS must stay required**:

   ```text
   Host=<your-endpoint>.neon.tech;Port=5432;Database=neondb;Username=<user>;Password=<password>;SSL Mode=Require
   ```

   (`SSL Mode=Require` is Npgsql's spelling of `sslmode=require`.)
3. This becomes the `ConnectionStrings__Postgres` secret in step 4.

## 2. Free SMTP — Resend or Brevo

The app **fails fast** in Production if `Email__Provider=Smtp` has no host (and `Logging` is forbidden
outside Development — it would log confirmation/reset tokens). Fill the `Email__Smtp__*` variables:

> ⚠️ **Render's free tier blocks outbound SMTP ports 25/465/587** (since Sept 2025,
> [changelog](https://render.com/changelog/free-web-services-will-no-longer-allow-outbound-traffic-to-smtp-ports)).
> The block **black-holes** the connection: nothing ever reaches the SMTP provider, the send only fails
> after the SMTP timeout, and — because sending is deliberately best-effort — **registration still
> returns 200**. The trace is repeated `Failed to send` errors in the Render logs (the outbox retries
> with backoff, ending in `Giving up on a … email after 5 attempts.`). Use the provider's
> **alternate port** (Resend `2587`, Brevo `2525` — same STARTTLS semantics), which is what the
> blueprint ships with.

| | **Resend** | **Brevo** |
|---|---|---|
| `Email__Smtp__Host` | `smtp.resend.com` | `smtp-relay.brevo.com` |
| `Email__Smtp__Port` | `2587` (**not** `587` — blocked, see above) | `2525` (**not** `587` — blocked, see above) |
| `Email__Smtp__UseStartTls` | `true` | `true` |
| `Email__Smtp__UserName` | `resend` (literal) | your Brevo login email |
| `Email__Smtp__Password` | a Resend API key | a Brevo SMTP key |
| `Email__FromAddress` | a sender at a domain you verified in Resend | a verified sender |

> ⚠️ **`onboarding@resend.dev` is a sandbox sender**: Resend delivers it **only to the Resend account
> owner's own inbox** — any other recipient is rejected at send time (and, again, silently swallowed).
> Fine for a first smoke test to your own address; useless for a public demo. To let arbitrary
> visitors receive confirmation emails, verify a domain in Resend (a couple of DNS records) and put a
> sender at that domain in `Email__FromAddress`.

## 3. Generate the three required keys

Same commands as the [Quickstart](../README.md#-quickstart); the app fails fast if any is missing or
malformed (the JWT key must base64-decode to ≥ 32 bytes):

```bash
openssl rand -base64 48   # → Jwt__SigningKey
openssl rand -base64 32   # → Crypto__Keys__k1
openssl rand -base64 32   # → Crypto__BlindIndexKey
```

Also pick the demo account credentials now: `Demo__SeedUser__Email` and a `Demo__SeedUser__Password`
that satisfies the Identity password policy (**≥ 12 characters**; the seed fails fast otherwise).

## 4. Deploy on Render — blueprint

1. Render dashboard → **New → Blueprint** → select your fork. Render reads
   [`render.yaml`](../render.yaml): a Docker web service built from the existing
   [`Dockerfile`](../Dockerfile), `plan: free`, `healthCheckPath: /health/ready` (the existing
   readiness endpoint, so a deploy only goes live when Postgres is reachable).
2. Render prompts for every `sync: false` secret: `ConnectionStrings__Postgres`, `Jwt__SigningKey`,
   `Crypto__Keys__k1`, `Crypto__BlindIndexKey`, `Email__Smtp__Password`, `Demo__SeedUser__Password`.
3. After the first deploy, replace the two `← your Render URL` placeholders (`App__PublicBaseUrl`,
   `Jwt__Issuer`) and `Passkey__ServerDomain` with the actual `onrender.com` hostname if you picked a
   different service name.

Flags the blueprint turns on (all default-off in the app):

| Variable | Why |
|---|---|
| `Docs__Enabled=true` | expose OpenAPI + Scalar in Production (docs are dev-only by default) |
| `Demo__Ui__Enabled=true` | serve the same-origin demo UI (`wwwroot/`) at `/` — register/login/2FA/passkeys/encrypted notes in the browser; same-origin is required because the WebAuthn challenge rides a cookie |
| `Demo__SeedUser__Enabled=true` | idempotently create a confirmed demo account at startup — and **reset visitor mutations** (restore the configured password, disable 2FA, remove passkeys) on every boot, so the shared demo login can never be bricked |
| `DataProtection__PersistKeysToDatabase=true` | free-tier restarts otherwise invalidate pending email links / in-flight passkey flows (needs migration #7, see step 5) |

### Behind Render's proxy — forwarded headers

`ForwardedHeaders__KnownNetworks__0=10.0.0.0/8` trusts Render's internal proxy network — the same
`ForwardedHeaders__KnownProxies__0` / `KnownNetworks__0` mechanism documented in
[`.env.example`](../.env.example). This matters twice:

- **HTTPS**: Render terminates TLS at its edge. If the proxy isn't trusted, `X-Forwarded-Proto` is
  ignored, the app sees `http`, and `UseHttpsRedirection` sends every request into a redirect loop.
- **Rate limiting**: the per-IP partition key comes from the restored client IP; without trust, every
  visitor shares the proxy's IP bucket.

### 512 MB RAM — Argon2id sizing

The default Argon2id cost (`m=64 MiB, t=3`) is sized for real servers; on a 512 MB instance a handful
of concurrent logins would OOM it (see the memory math in [`deployment.md`](./deployment.md)). The
blueprint drops to the OWASP-endorsed alternative profile via the existing knobs:

```text
Crypto__PasswordHashing__MemorySizeKib=19456   # 19 MiB
Crypto__PasswordHashing__Iterations=2
```

Because the full PHC string is stored, any hash created under different parameters **transparently
rehashes** on the next successful login — no data migration needed.

## 5. Apply migrations (no shell on the free tier)

Production **never migrates on startup** (deliberate — see
[`deployment.md`](./deployment.md#deploy-model--migrate-without-racing)), and Render's free tier has
no SSH/shell and no `preDeployCommand`. Two ways to apply the schema — both run against Neon, which
is publicly reachable:

**Option A — `dotnet ef` from your machine** (simplest):

```bash
dotnet tool restore
ConnectionStrings__Postgres="Host=…neon.tech;…;SSL Mode=Require" \
  dotnet ef database update --project src/AuthStarter.Infrastructure --startup-project src/AuthStarter.Api
```

(PowerShell: `$env:ConnectionStrings__Postgres = "…"` first, then the `dotnet ef` command.)

**Option B — the CI migration bundle** (the production-grade path): download the `migration-bundle`
artifact from CI (or `make bundle` locally) and run it from any linux-x64 machine:

```bash
./migrate --connection "Host=…neon.tech;…;SSL Mode=Require"
```

> On a **paid** instance type you'd instead wire the bundle into Render's `preDeployCommand`, which is
> exactly the "single gated step before rollout" model this repo's CI is built for.

Run the migrations **before** the first deploy finishes (the seeded demo user and the persisted
Data Protection key ring both need the schema; `/health/ready` stays unhealthy until the DB is usable).

## 6. Verify

1. `https://<service>.onrender.com/health/ready` → `Healthy`.
2. `/` serves the demo UI (`Demo__Ui__Enabled=true` at work) — sign in with the demo account and
   run the register/2FA/passkey/notes tour end to end.
3. `/scalar/v1` renders the interactive docs (`Docs__Enabled=true` at work).
4. `POST /api/v1/auth/login` with the demo credentials → `200` + a token pair (the seeded account is
   email-confirmed, so no confirmation round-trip is needed).
5. Logs (Render dashboard → Logs) show `Demo seed user created` on first boot; later restarts show
   `Demo seed user already exists; skipping`, or `Demo seed user reset to its known state` when a
   visitor had changed the account (password / 2FA / passkeys) — the seed is idempotent and self-healing.
6. **Email round-trip** — the health check can't cover SMTP, so test it explicitly: register with a
   fresh address you own; the response comes back immediately (emails are queued in a persistent,
   encrypted-at-rest outbox and sent by a background dispatcher with retry — a restart never loses
   them) and the confirmation email should arrive within seconds. Failure
   signature (invisible in the UI — sending is best-effort by design): a `Failed to send` error in
   the Render logs means the SMTP egress/credentials are broken; no error log but no mail means
   check the Resend/Brevo dashboard and the spam folder. Note that re-registering the same address
   never re-sends (anti-enumeration) — use the "resend confirmation" button on the register screen
   (or the standalone "Resend confirmation" link on the sign-in page) instead.

← back to the [README](../README.md) · see also [`deployment.md`](./deployment.md), [`configuration.md`](./configuration.md)
