# Testing & quality gates

> 🌐 **English** · [繁體中文](./testing.zh-TW.md)

> The test pyramid, why integration tests run against real PostgreSQL, and how coverage is enforced.
> ← back to the [README](../README.md).

## The pyramid — 364 test cases

| Project | Cases | What it covers | Real Postgres? |
|---|---:|---|:-:|
| `Domain.UnitTests` | 16 | entity/value‑object invariants (`RefreshToken` lifecycle, `EncryptedField` defensive copy + equality) | — |
| `Application.UnitTests` | 104 | command/query handlers + validators in isolation; the only project using NSubstitute | — |
| `Infrastructure.UnitTests` | 124 | crypto (Argon2id, AES‑GCM, envelope, blind index), JWT, email adapters | — |
| `Infrastructure.IntegrationTests` | 62 | services against a **real** Postgres container | ✅ |
| `Api.IntegrationTests` | 58 | full‑pipeline HTTP E2E via `WebApplicationFactory<Program>` | ✅ |
| **Total** | **364** | | |

> "364" counts **test cases** (`[Fact]` + each `[InlineData]`); the method count is 320. The codebase has **5 test
> projects**, not 6.

The shape is deliberate: lots of fast, dependency‑free unit tests at the base (the crypto and handler logic, where
bugs are subtle and feedback should be instant), and a focused band of integration/E2E tests at the top that prove
the wiring is real against a real database and a real HTTP pipeline.

## Framework

- **xUnit v3 on Microsoft.Testing.Platform (MTP)** — each test project is an executable test app, not a class
  library. The runner is pinned in `global.json` (`"test": { "runner": "Microsoft.Testing.Platform" }`).
- **Assertions are plain xUnit `Assert.*`** — no FluentAssertions/Shouldly (a 2026 licensing‑awareness choice,
  consistent with the rest of the repo).
- **NSubstitute** is used **only** in `Application.UnitTests`, and only at **port boundaries** (`IIdentityService`,
  `IJwtTokenService`, `IRefreshTokenService`, …). Infrastructure and integration tests use the **real**
  implementations — substituting them would test the mock, not the code.
- Test method names are `Given_When_Then` with underscores (`CA1707` is suppressed in `tests/Directory.Build.props`).

## Integration tests — Testcontainers + Respawn

Why not EF InMemory: it doesn't honor `citext`, `jsonb`, native enums, foreign keys, or unique‑index semantics, so
it gives false‑green results on exactly the database behavior this project relies on. Integration tests therefore run
against a real **`postgres:17`** container via **Testcontainers**.

The cost model is kept low:

- **One container per assembly.** Each integration assembly declares `[assembly: AssemblyFixture(typeof(...))]`
  (xUnit v3), so the container is started **once** and migrated **once** for the whole run — `PostgresFixture` (Infra)
  and `PostgresContainerFixture` (Api). The Api `WebApplicationFactory` subclasses are constructor‑injected the
  fixture's connection string and share the single container rather than each spinning up their own.
- **Per‑test isolation with Respawn.** Each test class resets data in `IAsyncLifetime.InitializeAsync` via
  `Respawner.ResetAsync` — xUnit creates a fresh class instance per test method, so every test starts from a clean
  table set. The Respawner preserves the schema, the native enum types, and `__EFMigrationsHistory`; it only wipes
  rows. (Respawn's string overload defaults to SQL Server — PostgreSQL requires an explicitly opened
  `NpgsqlConnection`, which the fixtures pass.)
- **Serial execution.** Both integration assemblies set `[assembly: CollectionBehavior(DisableTestParallelization =
  true)]`. A shared container + per‑test data reset *must* run serially. The Api assembly has a second, independent
  reason: multiple `WebApplicationFactory<Program>` instances boot `Program` in one process, and Serilog's bootstrap
  logger is a **process‑level static** — parallel startup races to freeze it ("the logger is already frozen").
- **Deterministic time.** A settable `TestClock : TimeProvider` is injected so expiry/rotation behavior can be
  triggered on demand rather than by sleeping.

## Exercising the crypto end to end (no mocks)

Two helpers let the E2E tests act as the *other side* of a real protocol instead of stubbing it:

- **Passkeys — a self‑built ES256 virtual authenticator** (`VirtualAuthenticator.cs`). It hand‑encodes the COSE
  EC2 P‑256 public key and a CBOR attestation object (`fmt:"none"`) with `System.Formats.Cbor`, and signs assertions
  as ASN.1 **DER** (WebAuthn requires DER, not raw `r‖s`). `PasskeyEndToEndTests` runs the full
  register‑begin → attestation → register‑complete → login‑begin → assertion → **server issues its own JWT** loop.
  (In tests only, `IdentityPasskeyOptions.ValidateOrigin` is relaxed because the in‑process TestServer is `http://`,
  which Identity's built‑in origin check rejects — a deployment‑specific control, not this project's code.)
- **2FA — self‑computed RFC 6238 TOTP** (`Totp.cs`). Identity's authenticator provider only *verifies* codes (the
  user's app generates them), so the test computes a valid code itself: HMAC‑SHA1, 30 s step, dynamic truncation,
  over the Base32 shared key. Used to confirm enrollment and complete a 2FA login.

## Coverage — the ratchet gate

`scripts/coverage.sh` (run locally via `make coverage` and in CI) is the quality gate:

- **Collector:** `Microsoft.Testing.Extensions.CodeCoverage` (MTP‑native — the VSTest‑era coverlet collector
  doesn't apply here). **Merge/report:** `dotnet-reportgenerator-globaltool` (a pinned local tool).
- It wipes stale `TestResults` first (so orphan coverage files can't inflate the number), runs each of the 5
  projects with `--minimum-expected-tests 1` (fails if the runner somehow ran zero tests), asserts each coverage
  file exists, then merges over the **four product assemblies** (`Domain`, `Application`, `Infrastructure`, `Api`).
  Migrations and `Microsoft.*`/`System.*` are filtered out.
- **Ratchet thresholds:** the gate floors at **line ≥ 85% / branch ≥ 75%** and currently measures **≈ 89% line /
  80% branch** — thresholds sit just below the current numbers to lock in coverage and block regressions; raise them
  as coverage improves.
- The tiny `AuthStarter.HealthCheck` probe is intentionally **excluded** from the coverage assemblies (it's
  container plumbing, not product logic), so the figures reflect the real code.

> Run per project, not `dotnet test AuthStarter.slnx` — the `.slnx` aggregate occasionally reports "zero tests
> executed" (`exit 5`) under MTP even when tests ran. The script and CI invoke each project's `.csproj` directly.

## What the integration/E2E tests actually prove

A few highlights that go beyond "it returns 200":

- **Refresh reuse → family revocation** is proven end to end: rotate a token, replay the old one, assert the whole
  family is dead (`AuthFlowEndToEndTests`).
- **2FA bypass is closed:** an MFA pending token used as an access token returns 401.
- **PII is really encrypted at rest:** after writing through the API, the test reads the raw column and asserts it's
  opaque `bytea`, then reads it back decrypted.
- **Keyset pagination is gap‑ and duplicate‑free across pages,** including when multiple notes are pinned to the
  same `CreatedAt` (a test forces the tie; the composite `(CreatedAt, Id)` cursor breaks it).
- **Concurrency invariants hold:** concurrent profile updates yield **at least one** success and any failures are
  `409` (never a `500`); concurrent registrations on one email yield **exactly one** success, the rest a clean
  conflict.

← back to the [README](../README.md) · see also [`deployment.md`](./deployment.md)
