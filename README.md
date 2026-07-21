# AuthStarter

> 🌐 **English** · [繁體中文](./README.zh-TW.md)

> A clone-and-run **C# / .NET 10 + PostgreSQL** backend template that showcases **modern authentication**
> (JWT access + rotating refresh tokens, Passkeys/WebAuthn, TOTP 2FA, email confirm/reset, optional Google OIDC)
> and **applied cryptography** (Argon2id password hashing, AES‑256‑GCM field encryption with envelope keys and a
> blind index). Built with **Clean Architecture**, fully containerized, tested against **real PostgreSQL**, and
> CI‑gated. Every technical choice here is one that holds up to scrutiny — and this README explains the *why*.

[![CI](https://github.com/maplestartend/authstarter/actions/workflows/ci.yml/badge.svg)](./.github/workflows/ci.yml)
[![CodeQL](https://github.com/maplestartend/authstarter/actions/workflows/codeql.yml/badge.svg)](./.github/workflows/codeql.yml)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17-336791)](https://www.postgresql.org/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](./LICENSE)

> ℹ️ The image's `org.opencontainers.image.source` provenance label is filled in automatically by CI from the GitHub repo context — no manual edit needed.

---

## 🎮 Live Demo

> **URL:** **<https://authstarter-api.onrender.com>** —
> deployed from [`render.yaml`](./render.yaml) following [`docs/deployment-render.md`](./docs/deployment-render.md).

- **Demo UI** — the root URL **`/`** serves a hand-written, same-origin demo console
  (opt-in `Demo__Ui__Enabled` flag; zero build step, zero CDN): register → confirm → sign in,
  watch the access-token countdown and **refresh-token rotation**, enroll **TOTP 2FA** from a QR code,
  register a **passkey and sign in passwordless** (WebAuthn — the reason the UI is served by the API
  itself: the challenge lives in a same-origin cookie), and create **AES-256-GCM-encrypted notes**.
  The console is **bilingual (English / Traditional Chinese)** — auto-detected from the browser, with
  a one-tap header toggle.
- **Demo account** — the deployment seeds a confirmed, ready-to-log-in demo user
  (`Demo__SeedUser__*` flags): **Email / Password:** `demo@authstarter.dev` / `Demo-AuthStarter-2026!`.
  Registration works too, but this demo sends mail through a test SMTP domain that only
  delivers to the maintainer's inbox — start from the demo account instead.
- **Interactive API docs** — Scalar UI at **`/scalar/v1`** (OpenAPI 3.1 at `/openapi/v1.json`),
  enabled in production via the opt-in `Docs__Enabled` flag.
- **30-second tour:** open **`/`** → sign in with the demo account (or register your own) →
  press **Refresh tokens** and watch the refresh token rotate → enable **TOTP 2FA** (scan the QR,
  login turns two-stage) → register a **passkey**, sign out and sign back in passwordless →
  create an **encrypted note**. Prefer raw HTTP? Everything is also in **`/scalar/v1`**.
- ⏳ **Free-tier cold start:** the instance sleeps after ~15 min of inactivity — the **first request can
  take up to a minute** while it wakes. Subsequent requests are fast.

| Sign in (passkey-first) | TOTP 2FA enrollment |
|---|---|
| ![Demo UI sign-in view](./docs/screenshots/demo-ui-signin.png) | ![Demo UI dashboard with the otpauth QR](./docs/screenshots/demo-ui-2fa-enroll.png) |

---

## Table of contents

- [Why this project exists](#why-this-project-exists)
- [What's inside](#whats-inside)
- [Quickstart](#-quickstart)
- [Architecture](#-architecture) · deep dive → [`docs/architecture.md`](./docs/architecture.md)
- [Authentication & the token lifecycle](#-authentication--the-token-lifecycle) · deep dive → [`docs/authentication.md`](./docs/authentication.md)
- [Cryptography](#-cryptography) · deep dive → [`docs/cryptography.md`](./docs/cryptography.md)
- [Security model](#-security-model)
- [API at a glance](#-api-at-a-glance) · full reference → [`docs/api.md`](./docs/api.md)
- [Configuration & secrets](#-configuration--secrets) · full reference → [`docs/configuration.md`](./docs/configuration.md)
- [Testing & quality gates](#-testing--quality-gates) · deep dive → [`docs/testing.md`](./docs/testing.md)
- [Containerization, CI/CD & operations](#-containerization-cicd--operations) · deep dive → [`docs/deployment.md`](./docs/deployment.md)
- [What I deliberately left out (and why)](#-what-i-deliberately-left-out-and-why)
- [Design decisions](#-design-decisions)
- [Tech stack](#-tech-stack)
- [License](#-license)

---

## Why this project exists

I'm a backend engineer, and "modern login + crypto, done correctly" is a topic that's easy to get *almost* right
and surprisingly hard to get *fully* right. This repo is my answer to "show me how you'd build authentication for a
real service" — a single, self‑contained API where:

- the **happy path is 100% complete** (register → confirm → login → access protected resources → refresh → logout),
- the **security details that usually get hand‑waved are implemented and tested** (refresh‑token reuse detection,
  alg‑confusion pinning, anti‑enumeration, IDOR prevention, nonce discipline, blind indexing), and
- the **operational story is real** (chiseled non‑root images, digest pinning, locked dependency restore, a CI gate
  with SAST + image + secret scanning, and a migration‑bundle deploy that never races on startup).

It is intentionally **one API, not a microservice blueprint**. Where a bigger system would change the answer
(separate identity provider, RS256 + JWKS, CQRS/outbox), I say so and explain the upgrade path rather than
over‑engineering today.

---

## What's inside

| Area | Highlights |
|---|---|
| **Auth** | Register / login / logout, JWT access (15 min, HS256 + `kid`), **rotating refresh tokens with family reuse detection**, role + **resource‑based** (owner‑only access) authorization |
| **Modern login** | **Passkeys / WebAuthn** (.NET 10 built‑in), **TOTP 2FA** with recovery codes, email confirmation, password reset, optional **Google OIDC** (config‑gated) |
| **Crypto** | **Argon2id** hashing (m=64 MiB, t=3, p=1) with transparent rehash + optional pepper, **AES‑256‑GCM** field encryption (AEAD, AAD = column name), **envelope encryption** (DEK selected by embedded `kid`), **HMAC blind index** for searchable ciphertext |
| **Data** | PostgreSQL 17, EF Core 10 + Npgsql, `citext` emails, client‑generated **UUIDv7** keys, native PG **enum**, `jsonb` + **GIN**, **keyset** pagination, code‑first migrations |
| **Production‑ready** | RFC 9457 ProblemDetails, FluentValidation, Serilog (compact JSON, header redaction), OpenTelemetry traces/metrics, per‑IP rate limiting, health checks, OpenAPI 3.1 + Scalar |
| **Quality** | **381 test cases** — xUnit v3 unit tests + **Testcontainers** integration tests on real Postgres (one container/assembly + Respawn), coverage ratchet gate, GitHub Actions CI (CodeQL, Trivy, gitleaks, dependency‑review) |

**2026 supply‑chain awareness** is baked in: this repo deliberately avoids packages that went commercial or had
sponsorship controversies in 2025 — **MediatR** (→ a ~30‑line hand‑rolled dispatcher), **AutoMapper** (→ flat
hand‑written DTOs), **FluentAssertions v8** / **Moq** (→ plain xUnit `Assert` + NSubstitute), **Duende** (→ no
self‑hosted IdP). Knowing *what to avoid and why* is itself a deliberate design decision.

---

## 🚀 Quickstart

The whole stack — API + PostgreSQL 17 + pgAdmin — comes up with one command.

```bash
cp .env.example .env          # then fill in the secrets (each is documented inline)
make up                       # = docker compose up --build -d
```

| What | Where |
|---|---|
| API + **Scalar** API explorer (dev) | <http://localhost:8080/scalar/v1> |
| OpenAPI 3.1 document (dev) | <http://localhost:8080/openapi/v1.json> |
| Liveness / Readiness probes | <http://localhost:8080/health/live> · <http://localhost:8080/health/ready> |
| pgAdmin (dev convenience) | <http://localhost:5050> |

> The compose file **fails fast** if `Jwt__SigningKey`, `Crypto__Keys__k1`, or `Crypto__BlindIndexKey` are unset
> (`${VAR:?}` gates) — secrets are never baked into the image. Generate them with
> `openssl rand -base64 48` (JWT) and `openssl rand -base64 32` (keys).

**Run locally without Docker** (needs a reachable PostgreSQL and the `dotnet-ef` local tool):

```bash
dotnet tool restore
dotnet ef database update --project src/AuthStarter.Infrastructure --startup-project src/AuthStarter.Api
dotnet run --project src/AuthStarter.Api
```

In **Development**, the app boots without any secrets: it generates **ephemeral in‑memory** HS256 / AES / HMAC keys
(logged with a warning) and migrates the schema on startup. In **Production** those escape hatches are off and the
app **fails fast** if a real secret is missing — it never serves with a placeholder key.

> **Windows / PowerShell** without `make`: run the underlying `dotnet` / `docker compose` commands shown in the
> [`Makefile`](./Makefile) (`make help` lists every target).

Common tasks:

```bash
make build         # dotnet build -c Release
make test          # all 381 test cases (integration tests need Docker)
make coverage      # collect coverage, merge a report, enforce the ratchet gate
make migration name=AddSomething   # scaffold an EF migration
make bundle        # produce the self-contained migration bundle for gated prod deploys
make down          # stop the stack
```

---

## 🧱 Architecture

**Clean Architecture** — dependencies always point **inward**. The Domain knows nothing about the framework; the
Application layer defines *ports* (interfaces) that Infrastructure implements; the Api is the composition root.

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

**The Identity trade‑off (a design decision):** ASP.NET Core Identity is used **only as a credential store** — it
gives us account lockout, email confirmation, 2FA and passkey plumbing for free. The Identity‑bound types
(`AppUser : IdentityUser<Guid>`) live in `Infrastructure/Identity`; the Application layer touches them only through
ports (`IIdentityService`, `IUserProfileService`, …). The interesting parts — **Argon2id hashing, JWT issuance,
refresh‑token rotation/reuse detection** — are hand‑written, not delegated to Identity. Pure domain entities
(`RefreshToken`, `SecureNote`) stay in Domain.

**No MediatR.** A ~30‑line `ISender` / `IRequestHandler` dispatcher (`Application/Common/Messaging`) caches a closed
invoker per request type, so steady state is one dictionary lookup + one virtual call — no per‑request reflection.

Full project tree, the **Vertical Slice vs Clean vs layered** discussion, the dependency‑rule rationale, and the DI
lifetime conventions (stateless → Singleton, DB‑touching → Scoped, injected `TimeProvider` everywhere) are in
**[`docs/architecture.md`](./docs/architecture.md)**.

---

## 🔑 Authentication & the token lifecycle

Login issues a **pair of tokens**:

- **Access token** — a short‑lived (**15 min**), self‑contained **JWT**, signed with **HS256** and a `kid` header,
  carrying minimal claims (`sub`, `jti`, `role`) and **no PII**. Sent on every request as `Authorization: Bearer`.
- **Refresh token** — a high‑entropy **opaque** value (`RandomNumberGenerator.GetBytes(64)`, base64url) — *not* a
  GUID. The database stores **only its SHA‑256 hash**, never the raw value. It carries an expiry (**7 days**), a
  `RevokedAt`, a `ReplacedByTokenHash`, and a **`Family`** id.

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

**Rotation + reuse detection** is the part most tutorials skip. On every refresh the old row is **rotated**
(revoked, and its successor's hash recorded) using an **atomic conditional `UPDATE`** (compare‑and‑swap) so two
concurrent refreshes can't fork the family. If a **revoked** refresh token is ever presented again — the signature
of a stolen, already‑rotated token — the server treats it as theft and **revokes the entire family**, forcing a
fresh login.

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

A `BackgroundService` periodically deletes **only expired** refresh rows (`ExecuteDeleteAsync`, hourly) — revoked
but unexpired rows are kept so reuse detection still works.

Beyond passwords, AuthStarter ships the full modern‑login set, each documented and E2E‑tested:

| Method | How it works here |
|---|---|
| **TOTP 2FA** | Login becomes two‑stage: stage 1 returns a **short‑lived MFA token** on a **separate audience** (`{aud}.2fa`) with a `purpose=mfa_pending` claim, so it **cannot** be replayed as an access token; stage 2 (`/auth/login/2fa`) exchanges it + a TOTP/recovery code for the real pair. |
| **Passkeys / WebAuthn** | .NET 10's built‑in passkey APIs; the server verifies attestation/assertion **without** planting a login cookie, then signs **our own JWT**. Passkey is treated as strong (primary) auth — no extra 2FA step. |
| **Email confirm / reset** | Identity token providers + a pluggable `IAccountEmailSender` (dev logs the link, prod sends SMTP). Reset invalidates **all** of the user's refresh tokens and clears lockout. |
| **Google OIDC** | Optional and **config‑gated** (404 when unconfigured). After Google verifies the user we **self‑sign our JWT** (no Identity cookie); 2FA is still enforced and only **verified‑email** identities may link/create an account. |

The complete token‑lifecycle narrative, the **HS256 → RS256/ES256 + JWKS** upgrade story, the **BFF / one‑time‑code
cookie delivery** options for SPAs, and the external‑login **account‑linking** threat notes are in
**[`docs/authentication.md`](./docs/authentication.md)**.

---

## 🔐 Cryptography

The concept this repo most often clears up: **encoding ≠ encryption ≠ hashing.** All three appear
here, used correctly:

| Technique | Reversible? | Used for | Implementation |
|---|---|---|---|
| **Encoding** (Base64/Base64Url) | Yes, no key — *not* security | wire‑formatting opaque tokens & ciphertext | BCL `Base64Url` |
| **Encryption** (AES‑256‑GCM) | Yes, **with the key** | PII at rest (note content, full name, DOB) | BCL `AesGcm` (AEAD) |
| **Hashing / KDF** (Argon2id) | **No** (one‑way) | passwords | Konscious Argon2id |

- **Passwords → Argon2id** (`m=64 MiB, t=3, p=1`, 16‑byte salt, 32‑byte output). The full **PHC‑encoded** string is
  stored, so the cost travels with the hash and logins **transparently rehash** when you raise the cost. An optional
  app‑wide **pepper** (Argon2 `KnownSecret`, held outside the DB) means a database dump alone isn't brute‑forceable.
- **PII → AES‑256‑GCM** (AEAD = confidentiality **and** integrity). Every encryption uses a fresh 96‑bit CSPRNG
  **nonce**; the **AAD is the column name**, so a ciphertext can't be silently moved to another field. The on‑disk
  `bytea` payload is self‑describing: `[ version | kidLen | kid | nonce(12) | ciphertext | tag(16) ]`. A tampered or
  misplaced ciphertext throws `AuthenticationTagMismatchException` — **never swallowed**.
- **Searchable ciphertext → blind index.** GCM ciphertext is opaque, so equality lookups (e.g. find a user by name)
  use a separate **HMAC‑SHA256** column over the normalized value, keyed independently of the encryption keys.
- **Envelope encryption.** Data is encrypted under a **DEK** chosen by `Crypto:ActiveKeyId`; the embedded `kid`
  lets rotated‑out keys still decrypt old data. Key **rotation is cheap** — add a key, bump `ActiveKeyId`, keep the
  old ids around. (In prod a KEK that never leaves a KMS wraps the DEKs.)

Nonce discipline, the 2³² rekey budget, why GCM nonce reuse is catastrophic, and why **Data Protection** is only
for short‑lived state (not long‑term PII) are covered in **[`docs/cryptography.md`](./docs/cryptography.md)**.

---

## 🛡 Security model

| Concern | How it's handled |
|---|---|
| **User enumeration** | Register / resend‑confirmation / forgot‑password always return the **same neutral 200**; login / passkey‑login failures return one **generic 401**; "user not found" and "wrong password" are indistinguishable, with timing equalized via a dummy hash. |
| **IDOR / object‑level authz** | Authenticated endpoints **never trust a body‑supplied user id** — the id is taken from the token's `sub` and the command is rewritten `with { UserId = GetUserId() }`. A note you don't own returns the **same 404** as a missing note (no existence leak), enforced by a resource‑based `AuthorizationHandler`. |
| **Token theft** | Refresh reuse → **family revocation**; access tokens pin `ValidAlgorithms = [HS256]` (blocks `alg:none` / alg‑confusion), `ClockSkew = Zero`, and validate issuer/audience/lifetime/key. |
| **Brute force** | Per‑IP fixed‑window **rate limiting** on all auth endpoints (default 10 / 60 s, `429` + `Retry-After`); account **lockout** after 5 failures for 15 min; Argon2id makes each guess expensive. |
| **Secret hygiene** | Secrets live in env vars / user‑secrets / KMS — **never** in `appsettings.json`, the repo, or image layers. `.env` is gitignored (`.env.example` is the committed template); CI runs **gitleaks**; misconfiguration **fails fast** at startup. |
| **PII at rest** | Encrypted with AES‑256‑GCM before it touches the database; the DB only ever sees opaque `bytea`. Logs **never** include `Authorization` / `Cookie` headers. |
| **Transport** | `UseHttpsRedirection` + **HSTS** (`UseHsts`, non‑Development only); Postgres `sslmode=require` in prod. TLS is typically terminated at the reverse proxy (see [`docs/deployment.md`](./docs/deployment.md)). |

---

## 📇 API at a glance

All routes are URL‑segment versioned under **`/api/v1`**; responses are RFC 9457 `application/problem+json` on
error and carry `traceId` + `correlationId`. Auth‑family endpoints are rate‑limited.

| Group | Representative endpoints | Auth |
|---|---|---|
| **Auth** `…/auth` | `POST register · login · login/2fa · refresh · logout · confirm-email · forgot-password · reset-password` | anonymous |
| **2FA** `…/auth/2fa` | `GET status` · `POST enroll · enroll/confirm · disable · recovery-codes` | bearer |
| **Passkeys** `…/auth/passkeys` | `POST register/begin · register/complete · login/begin · login/complete` · `GET /` · `PUT/DELETE {id}` | mixed |
| **External** `…/auth/external` | `GET google/start · google/callback` (config‑gated → 404 if off) | anonymous |
| **Notes** `…/notes` | `POST /` · `GET /{id}` · `GET /` (owner‑scoped, AES‑GCM content, keyset paging) | bearer |
| **Users** `…/users` | `GET/PUT me` · `GET /` (admin‑only, keyset paging) | bearer / admin |

The complete endpoint reference (every route, status code, request/response shape, the RFC 9457 error model, and a
copy‑pasteable end‑to‑end curl flow) is in **[`docs/api.md`](./docs/api.md)**. Live, try‑it docs are at
`/scalar/v1` when running in Development — and in production too when the opt‑in `Docs:Enabled` flag is
on (default off; used by the public demo).

---

## ⚙️ Configuration & secrets

Configuration follows the **Options pattern** with **fail‑fast validation** (`ValidateOnStart`). Non‑secret tuning
lives in [`appsettings.json`](./src/AuthStarter.Api/appsettings.json); **every secret is injected** from the
environment / user‑secrets / KMS. Environment variables use the standard `__` → `:` convention (e.g.
`Crypto__Keys__k1`).

What **fails fast in production** when missing or wrong: the JWT signing key (must base64‑decode to ≥ 32 bytes), the
AES DEKs and blind‑index key, an `Email:Provider=Smtp` with no host, an `Email:Provider=Logging` outside Development
(it would log reset tokens), an out‑of‑range token lifetime, an invalid CORS origin / proxy IP / OTLP URL, a
`Demo:SeedUser` enabled without email/password (or with a password below the Identity policy), and more.

Three **opt‑in, default‑off** flags exist for public‑demo deployments (each documented in
[`.env.example`](./.env.example)): `Docs__Enabled` (OpenAPI + Scalar outside Development),
`Demo__SeedUser__*` (idempotently seed a confirmed demo account at startup, via the regular
`UserManager` path — Argon2id and the password policy included), and
`DataProtection__PersistKeysToDatabase` (persist the key ring to Postgres so restarts don't invalidate
pending email links / passkey flows).

The full key‑by‑key reference (section, secret?, default, validation, dev‑only flags) and the complete secret + PII
hygiene story are in **[`docs/configuration.md`](./docs/configuration.md)**.

---

## 🧪 Testing & quality gates

**381 test cases**, shaped as a pyramid:

| Project | Cases | Scope | Postgres? |
|---|---:|---|:-:|
| `Domain.UnitTests` | 16 | entity / value‑object invariants | — |
| `Application.UnitTests` | 104 | handlers + validators (NSubstitute only at port boundaries) | — |
| `Infrastructure.UnitTests` | 135 | crypto, JWT, email adapters | — |
| `Infrastructure.IntegrationTests` | 67 | services against **real** Postgres | ✅ |
| `Api.IntegrationTests` | 59 | full‑pipeline HTTP E2E via `WebApplicationFactory<Program>` | ✅ |

- Integration tests use **Testcontainers** (`postgres:17`) — **one container per assembly** (`[assembly:
  AssemblyFixture]`, started + migrated once) with **Respawn** resetting data between tests. Never EF InMemory,
  which doesn't honor `citext` / `jsonb` / native‑enum / FK semantics.
- Passkey E2E uses a **self‑built ES256 virtual authenticator** (`System.Formats.Cbor`); 2FA E2E computes **RFC 6238
  TOTP** itself — so the crypto round‑trips are exercised end to end, not mocked.
- Assertions are **plain xUnit `Assert`** (no FluentAssertions/Shouldly); mocking is **NSubstitute**, confined to
  the Application layer's port interfaces.
- **Coverage ratchet gate** (`scripts/coverage.sh`, also run in CI): MTP‑native code coverage merged by
  ReportGenerator over the 4 product assemblies, floored at **line ≥ 85% / branch ≥ 75%** (measured ≈ 89% / 80%).

Test‑infrastructure design, the Respawn/serial‑execution rationale, and the virtual‑authenticator details are in
**[`docs/testing.md`](./docs/testing.md)**.

---

## 📦 Containerization, CI/CD & operations

- **Image:** multi‑stage `sdk:10.0 → aspnet:10.0-noble-chiseled`, **both pinned by `@sha256` digest**, runs as the
  built‑in **non‑root** `app` user on port **8080**. Restore is **`--locked-mode`** against committed
  `packages.lock.json` for bit‑reproducible builds. A tiny dependency‑free **`HEALTHCHECK` probe** (`healthcheck.dll`)
  hits `/health/ready` because chiseled has no shell/curl.
- **Compose (dev):** API + `postgres:17` + pgAdmin; the API runs with `cap_drop: ALL` + `no-new-privileges` and a
  **1 GiB** memory limit (sized for resident baseline + concurrent Argon2id at 64 MiB each — 512 MiB would OOM under
  load). Secrets are `${VAR:?}`‑gated.
- **CI (`.github/workflows/ci.yml`):** `build → test (coverage gate) → image‑scan (**Trivy**, fails on HIGH/CRITICAL)
  → migration‑bundle`, plus **gitleaks** and PR **dependency‑review**; **CodeQL** runs on push/PR and weekly. **Every
  action is pinned to a full commit SHA**, the default `GITHUB_TOKEN` is `contents: read`, and write scopes are
  granted per‑job.
- **Deploy model:** prod **does not migrate on startup** (replicas would race a half‑applied schema). CI publishes a
  **self‑contained migration bundle** to run as a gated step; promote the **same image digest** that was scanned
  (build‑once, promote). In Kubernetes, wire **liveness → `/health/live`** (process up, no DB) and
  **readiness → `/health/ready`** (Postgres reachable).

The Dockerfile walkthrough, the full CI job graph, branch‑protection required checks, the lockfile gotcha, and
scaling notes are in **[`docs/deployment.md`](./docs/deployment.md)**. To spin up the **free public demo**
(Render + Neon + free SMTP, with the demo‑specific flags and free‑tier Argon2id sizing), follow
**[`docs/deployment-render.md`](./docs/deployment-render.md)** — the blueprint is [`render.yaml`](./render.yaml).

---

## 🧯 What I deliberately left out (and why)

- **A self‑hosted OIDC/identity server** (Duende/OpenIddict). Overkill for a single API; the right move at
  multi‑service scale is to move issuance to a real IdP — I describe that upgrade instead of half‑building it.
- **RS256 / ES256 + JWKS.** HS256 is correct for one self‑contained API that both issues and validates. The `kid`
  header and the service seams are already in place so switching to asymmetric keys + a JWKS endpoint is a clean,
  additive change — see [`docs/authentication.md`](./docs/authentication.md).
- **SMS 2FA.** SIM‑swap‑prone and costly; TOTP + passkeys cover the same need better.
- **Cookie/BFF token delivery in the API itself.** Tokens travel in the response body / `Authorization` header so
  the template stays SPA‑ and mobile‑agnostic. The BFF / one‑time‑code cookie pattern (the IETF‑recommended
  browser posture) is documented as the production front‑end option.
- **MediatR / AutoMapper / FluentAssertions / Moq / Duende.** Avoided for 2026 licensing/supply‑chain reasons (see
  [What's inside](#whats-inside)).
- **A global Argon2 concurrency gate.** Called out as known production hardening — Argon2's 64 MiB/hash needs a
  concurrency cap under heavy load (the per‑IP rate limit throttles one source but isn't a global cap).

---

## 💡 Design decisions

1. **Hashing vs encryption vs encoding** — when each applies, and why passwords are *never* encrypted.
2. **Refresh rotation + reuse detection** — how family revocation defeats a stolen, replayed token, and why the
   rotation is an atomic compare‑and‑swap.
3. **HS256 vs RS256/ES256 + JWKS** — when to switch, and how `kid` enables key rotation.
4. **AES‑GCM as AEAD** — nonce discipline, AAD = column name, blind index for searchability, envelope encryption for
   cheap key rotation.
5. **Clean Architecture with Identity** — keeping the Domain pure via ports while still getting Identity's plumbing.
6. **Resource‑based authorization** — expressing "owner‑only access" rules that roles/claims can't.
7. **2026 package‑licensing awareness** — recognizing and routing around commercialized dependencies.
8. **Dev vs prod by design** — migrate‑on‑startup, ephemeral keys, and email transport differ on purpose, and each
   difference fails safe.

---

## 🧰 Tech stack

| Concern | Choice |
|---|---|
| Runtime / language | **.NET 10** (LTS) + **C# 14** |
| Web | ASP.NET Core Web API, thin controllers |
| Database | **PostgreSQL 17** (pinned) |
| ORM | **EF Core 10** + Npgsql 10.0.2 (pooled `NpgsqlDataSource`) |
| Credential store | ASP.NET Core Identity (store only) |
| JWT | `Microsoft.IdentityModel.JsonWebTokens` (issue) + `JwtBearer` (validate), HS256 + `kid` |
| Password hash | **Argon2id** (`Konscious.Security.Cryptography.Argon2`) |
| Field encryption | **AES‑256‑GCM** (BCL `AesGcm`) + EF `ValueConverter` |
| Validation | **FluentValidation 12** via a manual action filter |
| Result/error | **ErrorOr** + `AddProblemDetails` → **RFC 9457** |
| API docs | built‑in **OpenAPI 3.1** + **Scalar** UI |
| API versioning | **Asp.Versioning** (URL segment `/api/v1`) |
| Rate limiting | built‑in `RateLimiter` (per‑IP, 429 + ProblemDetails) |
| Logging | **Serilog** (compact JSON to stdout, header redaction) |
| Tracing/metrics | **OpenTelemetry** (ASP.NET Core / HttpClient / runtime / Npgsql, OTLP) |
| Health | `AspNetCore.HealthChecks.NpgSql` (`/health/live`, `/health/ready`) |
| Testing | **xUnit v3** (MTP) + NSubstitute + **Testcontainers** + Respawn |
| Container | chiseled non‑root, port 8080, digest‑pinned |
| CI/CD | **GitHub Actions** (CodeQL, Trivy, gitleaks, dependency‑review), SHA‑pinned |

---

## 📄 License

[MIT](./LICENSE) — use it as a starting point for your own services.
