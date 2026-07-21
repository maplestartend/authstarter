# Architecture

> 🌐 **English** · [繁體中文](./architecture.zh-TW.md)

> How AuthStarter is structured, the dependency rules it follows, and the design trade‑offs behind them.
> ← back to the [README](../README.md).

## Clean Architecture in one rule

Dependencies point **inward**. Inner layers know nothing about outer ones:

```
Api ──▶ Application ──▶ Domain
            ▲                ▲
            └──── Infrastructure ────┘   (implements Application ports, references Domain)
```

- **Domain** — pure C#, zero framework references. Entities (`RefreshToken`, `SecureNote`), value objects
  (`EncryptedField`), enums (`NoteCategory`), and small cross‑cutting interfaces (`IAuditable` for audit timestamps,
  `IOwnedResource` for ownership).
- **Application** — use cases. Each is a `Command`/`Query` + `Handler` (+ `Validator`). It defines **port
  interfaces** (`IIdentityService`, `IJwtTokenService`, `IRefreshTokenService`, `IFieldEncryptor`, `IBlindIndex`,
  `IUserProfileService`, `ITwoFactorService`, `IPasskeyService`, `IAccountEmailSender`, `IExternalAuthService`,
  `IAppDbContext`) and depends only on them.
- **Infrastructure** — the adapters that implement those ports: EF Core + the Identity store, the crypto
  primitives, JWT issuance, refresh‑token rotation, email, and background jobs. Implementations are `internal` and
  exposed to tests via `InternalsVisibleTo`.
- **Api** — the composition root: thin controllers, the middleware pipeline, JWT bearer validation, CORS,
  authorization policies, and the resource‑based authorization handler.

There are **5 source projects** (`Domain`, `Application`, `Infrastructure`, `Api`, plus a tiny dependency‑free
`HealthCheck` console used as the container probe) and **5 test projects**.

## Full project tree

```
pd_project/
├─ AuthStarter.slnx                      # SDK-style .slnx solution
├─ global.json                           # pins .NET 10 SDK + Microsoft.Testing.Platform runner
├─ Directory.Build.props                 # warnings-as-errors, code-style-in-build, lockfile, determinism
├─ Directory.Packages.props              # Central Package Management (all versions pinned)
├─ .editorconfig                         # analyzer tuning + EF-migration generated_code exemptions
├─ Dockerfile / docker-compose.yml / .env.example
├─ Makefile / scripts/coverage.sh
├─ .github/workflows/{ci.yml, codeql.yml} · dependabot.yml · .gitleaks.toml
│
├─ src/
│  ├─ AuthStarter.Domain/
│  │  ├─ Entities/            RefreshToken.cs, SecureNote.cs
│  │  ├─ ValueObjects/        EncryptedField.cs
│  │  ├─ Enums/               NoteCategory.cs
│  │  └─ Common/              IAuditable.cs, IOwnedResource.cs
│  │
│  ├─ AuthStarter.Application/
│  │  ├─ Common/
│  │  │  ├─ Messaging/        ISender, IRequest, IRequestHandler, Dispatcher  (the MediatR replacement)
│  │  │  ├─ Interfaces/       the port interfaces (see above)
│  │  │  └─ Pagination/       KeysetCursor, KeysetPage
│  │  ├─ Auth/                Register, Login, RefreshToken, Logout, ConfirmEmail, ResendConfirmation,
│  │  │                       ForgotPassword, ResetPassword, TwoFactor/*, Passkey/*, ExternalLogin
│  │  ├─ Users/               GetMyProfile, UpdateProfile, ListUsers
│  │  ├─ SecureNotes/         CreateNote, GetNote, ListNotes
│  │  └─ DependencyInjection.cs   (AddApplication: dispatcher + assembly-scan handlers/validators)
│  │
│  ├─ AuthStarter.Infrastructure/
│  │  ├─ Identity/            AppUser, AppRole, IdentityService, TwoFactorService, PasskeyService,
│  │  │                       ExternalAuthService, UserProfileService, PasswordResetTokenProvider
│  │  ├─ Crypto/              Argon2PasswordHasher, Argon2EncodedHash, AesGcmFieldEncryptor,
│  │  │                       FieldCipherCodec, EnvelopeKeyProvider, HmacBlindIndex, CryptoStartupValidator
│  │  ├─ Tokens/              JwtTokenService, JwtOptions(+Validator), JwtSigningKey, RefreshTokenService,
│  │  │                       ExpiredRefreshTokenCleanupService
│  │  ├─ Persistence/         AppDbContext, AppDataSource, Configurations/, Converters/, Interceptors/,
│  │  │                       ValueGeneration/, Migrations/, DesignTimeDbContextFactory
│  │  ├─ Email/               AccountEmailSender, IEmailTransport (Logging/Smtp), EmailSendThrottle, EmailOptions; persistent outbox (EmailOutbox, EmailOutboxProcessor, EmailDispatcherService → email_outbox table)
│  │  └─ DependencyInjection.cs   (AddInfrastructure: data source, EF, crypto, identity, JWT, refresh, email)
│  │
│  ├─ AuthStarter.Api/
│  │  ├─ Program.cs           ordered middleware pipeline + composition root
│  │  ├─ Controllers/         Auth, TwoFactor, Passkey, ExternalAuth, SecureNotes, Users  (all thin)
│  │  ├─ Common/
│  │  │  ├─ Api/              ApiControllerBase  (ErrorOr → HTTP, GetUserId from sub)
│  │  │  ├─ Auth/             AddJwtAuthentication, AddGoogleAuthentication
│  │  │  ├─ Errors/           GlobalExceptionHandler (IExceptionHandler → RFC 9457)
│  │  │  ├─ Filters/          ValidationFilter (FluentValidation → 400)
│  │  │  ├─ Http/             CorrelationIdMiddleware, ForwardedHeaders
│  │  │  ├─ Cors/ RateLimiting/ Observability/ Versioning/
│  │  ├─ Authorization/       ResourceOwnerRequirement + handler, AuthorizationPolicies
│  │  └─ appsettings(.Development).json
│  │
│  └─ AuthStarter.HealthCheck/    standalone probe → healthcheck.dll (zero NuGet deps)
│
└─ tests/
   ├─ AuthStarter.Domain.UnitTests/
   ├─ AuthStarter.Application.UnitTests/
   ├─ AuthStarter.Infrastructure.UnitTests/
   ├─ AuthStarter.Infrastructure.IntegrationTests/   (Testcontainers + Respawn)
   └─ AuthStarter.Api.IntegrationTests/              (WebApplicationFactory + Testcontainers + Respawn)
```

## The Identity trade‑off

A textbook Clean Architecture keeps the Domain free of *every* framework type. ASP.NET Core Identity, though,
hard‑wires `IdentityUser<TKey>`. Rather than reimplement account lockout, email‑confirmation tokens, 2FA stores and
the WebAuthn passkey tables, AuthStarter uses Identity **as a credential store only** and isolates it:

- `AppUser : IdentityUser<Guid>` and `AppRole : IdentityRole<Guid>` live in `Infrastructure/Identity`, never in
  Domain.
- The Application layer reaches users exclusively through ports (`IIdentityService`, `IUserProfileService`,
  `ITwoFactorService`, `IPasskeyService`, `IExternalAuthService`). It never references `UserManager<AppUser>`.
- `AppDbContext : IdentityDbContext<AppUser, AppRole, Guid>` implements the Application port `IAppDbContext`.

This is the same pragmatic compromise the well‑known Jason Taylor Clean Architecture template makes, and it's worth
being able to articulate: *the dependency rule is a means to testability and replaceability, not a religion — we pay
a small, contained price (Identity types in Infrastructure) to avoid reimplementing security‑critical plumbing.*

The parts that are genuinely interesting are **not** delegated to Identity: Argon2id hashing, JWT issuance, and
refresh‑token rotation/reuse detection are all hand‑written in `Infrastructure/Crypto` and `Infrastructure/Tokens`.

## Vertical Slice vs Clean vs N‑layer

AuthStarter is **Clean Architecture with a vertical‑slice flavor inside the Application layer**:

- **Layered (N‑tier)** alone tends to grow horizontal "Services"/"Repositories" god‑folders and leaks persistence
  concerns upward. Rejected as the top‑level shape.
- **Pure Vertical Slice Architecture (VSA)** organizes everything by feature with minimal shared abstractions. Great
  for write‑heavy CRUD, but it gives weaker guarantees about *what may depend on what* — exactly the guarantee that
  matters when the subject is security.
- **Chosen:** Clean Architecture for the hard dependency rule (Domain purity, ports), but each use case is a
  **self‑contained slice** (`Command` + `Handler` + `Validator` + DTO in one folder) rather than a shared
  service class. You get VSA's locality and Clean's dependency discipline at once.

## The dispatcher (no MediatR)

MediatR moved to a commercial license in 2025, so this repo ships a ~30‑line replacement in
`Application/Common/Messaging`:

- `ISender.Send<TResponse>(IRequest<TResponse>, ct)` — injected into controllers.
- `IRequestHandler<TRequest, TResponse>` — exactly one handler per request type.
- `Dispatcher` caches a closed `HandlerInvoker` per request `Type` in a `static ConcurrentDictionary`. The one‑time
  reflection (`MakeGenericType` + `Activator.CreateInstance`) runs once per request type; steady state is a
  dictionary lookup + a virtual call — **no per‑request reflection**, unlike a naïve `dynamic` dispatch.
- `AddApplication()` scans the assembly and registers every concrete `IRequestHandler<,>` and FluentValidation
  `IValidator<>` as **Scoped**. Validators are executed by the Api's `ValidationFilter` *before* the handler — the
  dispatcher itself stays a thin send‑to‑handler, no behavior pipeline required.

It is not a full MediatR clone (no notifications, no streaming, no pipeline behaviors) — and it doesn't need to be.

## Cross‑cutting pipeline & DI conventions

`Program.cs` builds an explicitly ordered middleware pipeline (order matters):

```
UseForwardedHeaders          → restore real client IP/scheme first (rate-limit partition depends on it)
UseSerilogRequestLogging     → structured request log, NO headers (Authorization/Cookie never logged)
CorrelationIdMiddleware      → assign/propagate X-Correlation-Id into LogContext + response
UseExceptionHandler          → GlobalExceptionHandler → RFC 9457 500 (never leaks stack to client)
[Development only]           → migrate DB on startup, MapOpenApi (/openapi/v1.json), Scalar (/scalar/v1)
UseHsts  [non-Development]   → emit Strict-Transport-Security in prod (skipped in dev to not poison localhost)
UseHttpsRedirection
UseCors                      → before auth: answer cross-origin preflight first
UseRateLimiter               → before auth: protect anonymous endpoints (refresh) & throttle floods
UseAuthentication            → parse bearer token → ClaimsPrincipal
UseAuthorization             → policy / resource-owner decisions
MapControllers
MapHealthChecks              → /health/live (no checks) and /health/ready (Npgsql, "ready" tag)
```

**DI lifetime conventions** (used consistently across the codebase):

- **Singleton** for stateless/app‑wide services: the pooled `NpgsqlDataSource`, `TimeProvider.System`, the audit
  interceptor, and all crypto adapters (Argon2id hasher, AES‑GCM encryptor, blind index, JWT issuer).
- **Scoped** for anything that touches the DB per request: `ISender`/handlers/validators, `AppDbContext`,
  `IAppDbContext`, and the refresh‑token service.
- **Injected `TimeProvider`** everywhere instead of `DateTime.UtcNow`, so timestamps (and the cleanup
  `PeriodicTimer`) are deterministic and tests can substitute a fake clock.
- **Options + `ValidateOnStart`** for configuration, so misconfiguration aborts startup instead of failing on the
  first request. (Crypto validates eagerly via a `CryptoStartupValidator` hosted service instead, achieving the
  same fail‑fast.)

## Where to look next

- Token lifecycle and the auth flows → [`authentication.md`](./authentication.md)
- Crypto primitives → [`cryptography.md`](./cryptography.md)
- Persistence/EF/PostgreSQL depth is summarized in [`deployment.md`](./deployment.md) and the migration list there.
