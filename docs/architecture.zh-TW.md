# 架構

> 🌐 [English](./architecture.md) · **繁體中文**

> AuthStarter 如何被組織、它所遵循的相依性規則，以及這些規則背後的設計取捨。
> ← 返回 [README](../README.zh-TW.md)。

## 一條規則講完 Clean Architecture

相依性一律指向**內層**。內層對外層一無所知：

```
Api ──▶ Application ──▶ Domain
            ▲                ▲
            └──── Infrastructure ────┘   (implements Application ports, references Domain)
```

- **Domain** — 純 C#，零框架相依。包含 entities（`RefreshToken`、`SecureNote`）、value objects
  （`EncryptedField`）、enums（`NoteCategory`），以及小型的橫切介面（`IAuditable` 負責 audit timestamps、
  `IOwnedResource` 負責 ownership）。
- **Application** — use cases。每一個都是 `Command`/`Query` + `Handler`（+ `Validator`）。它定義**port
  介面**（`IIdentityService`、`IJwtTokenService`、`IRefreshTokenService`、`IFieldEncryptor`、`IBlindIndex`、
  `IUserProfileService`、`ITwoFactorService`、`IPasskeyService`、`IAccountEmailSender`、`IExternalAuthService`、
  `IAppDbContext`），並且只相依於它們。
- **Infrastructure** — 實作那些 port 的 adapters：EF Core + Identity store、crypto
  primitives、JWT 簽發、refresh‑token rotation、email，以及背景工作。實作皆為 `internal`，並透過
  `InternalsVisibleTo` 開放給測試使用。
- **Api** — composition root：輕薄的 controllers、middleware pipeline、JWT bearer 驗證、CORS、
  authorization policies，以及以資源為基礎的 authorization handler。

總共有 **5 個原始碼專案**（`Domain`、`Application`、`Infrastructure`、`Api`，再加上一個微小且無相依的
`HealthCheck` console，作為容器的探針使用）以及 **5 個測試專案**。

## 完整專案樹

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
│  │  ├─ Email/               AccountEmailSender, IEmailTransport (Logging/Smtp), EmailSendThrottle, EmailOptions；持久化 outbox（EmailOutbox, EmailOutboxProcessor, EmailDispatcherService → email_outbox 表）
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

## Identity 的取捨

教科書式的 Clean Architecture 會讓 Domain 完全不碰*任何*框架型別。然而 ASP.NET Core Identity
把 `IdentityUser<TKey>` 寫死進去了。與其重新實作 account lockout、email‑confirmation tokens、2FA stores 以及
WebAuthn passkey 資料表，AuthStarter 選擇**只把 Identity 當作 credential store 使用**，並將它隔離起來：

- `AppUser : IdentityUser<Guid>` 與 `AppRole : IdentityRole<Guid>` 位於 `Infrastructure/Identity`，絕不出現在
  Domain。
- Application 層存取使用者一律透過 ports（`IIdentityService`、`IUserProfileService`、
  `ITwoFactorService`、`IPasskeyService`、`IExternalAuthService`）。它從不直接參照 `UserManager<AppUser>`。
- `AppDbContext : IdentityDbContext<AppUser, AppRole, Guid>` 實作了 Application 的 port `IAppDbContext`。

這與知名的 Jason Taylor Clean Architecture 範本所做的務實妥協如出一轍，而且值得能夠清楚說明：*相依性規則
是達成可測試性與可替換性的手段，而非教條——我們付出一個微小且受控的代價（Identity 型別留在 Infrastructure），
以換取不必重新實作攸關安全的底層機制。*

真正有意思的部分**並沒有**委派給 Identity：Argon2id hashing、JWT 簽發，以及
refresh‑token rotation/reuse detection，全都是在 `Infrastructure/Crypto` 與 `Infrastructure/Tokens` 中手寫的。

## Vertical Slice vs Clean vs N‑layer

AuthStarter 是**以 Clean Architecture 為骨架，並在 Application 層內帶有 vertical‑slice 風味**：

- **Layered（N‑tier）** 單獨使用時，往往會長出橫向的「Services」/「Repositories」巨型資料夾，並把持久化的
  細節向上洩漏。因此被否決作為頂層的形態。
- **純粹的 Vertical Slice Architecture（VSA）** 以功能為單位組織一切，共用抽象極少。對於寫入密集的 CRUD
  很棒，但它對*什麼可以相依於什麼*提供的保證較弱——而當主題是安全時，這正是最重要的保證。
- **最終選擇：** 採用 Clean Architecture 來落實嚴格的相依性規則（Domain purity、ports），但每一個 use case
  都是一個**自成一體的 slice**（`Command` + `Handler` + `Validator` + DTO 集中在同一個資料夾），而不是共用的
  service class。你可以同時得到 VSA 的區域性與 Clean 的相依性紀律。

## dispatcher（不用 MediatR）

MediatR 在 2025 年轉為商業授權，因此本 repo 在
`Application/Common/Messaging` 中內建了一個約 30 行的替代品：

- `ISender.Send<TResponse>(IRequest<TResponse>, ct)` — 注入到 controllers。
- `IRequestHandler<TRequest, TResponse>` — 每種 request type 恰好對應一個 handler。
- `Dispatcher` 會在一個 `static ConcurrentDictionary` 中，為每個 request `Type` 快取一個封閉的 `HandlerInvoker`。
  那一次性的 reflection（`MakeGenericType` + `Activator.CreateInstance`）每種 request type 只跑一次；穩態下就只是一次
  dictionary lookup + 一次 virtual call——**沒有每次請求的 reflection**，這一點與天真的 `dynamic` dispatch 不同。
- `AddApplication()` 會掃描 assembly，並把每一個具體的 `IRequestHandler<,>` 以及 FluentValidation 的
  `IValidator<>` 都註冊為 **Scoped**。Validators 由 Api 的 `ValidationFilter` 在 handler *之前*執行——因此
  dispatcher 本身維持成一個輕薄的 send‑to‑handler，不需要任何 behavior pipeline。

它並不是一個完整的 MediatR 複製品（沒有 notifications、沒有 streaming、沒有 pipeline behaviors）——而且它也不需要。

## 橫切 pipeline 與 DI 慣例

`Program.cs` 建立了一條有明確順序的 middleware pipeline（順序很重要）：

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

**DI lifetime 慣例**（在整個程式碼庫中一致採用）：

- **Singleton** 用於無狀態／全應用範圍的服務：pooled 的 `NpgsqlDataSource`、`TimeProvider.System`、audit
  interceptor，以及所有 crypto adapters（Argon2id hasher、AES‑GCM encryptor、blind index、JWT issuer）。
- **Scoped** 用於任何會在每次請求時碰到 DB 的服務：`ISender`/handlers/validators、`AppDbContext`、
  `IAppDbContext`，以及 refresh‑token service。
- 到處都**注入 `TimeProvider`**，而不是用 `DateTime.UtcNow`，如此一來 timestamps（以及 cleanup 用的
  `PeriodicTimer`）都是可決定的，測試也能替換成假的時鐘。
- 針對設定採用 **Options + `ValidateOnStart`**，讓設定錯誤在啟動時就中止，而不是等到第一個請求才失敗。
  （Crypto 則改由一個 `CryptoStartupValidator` hosted service 提前驗證，達成同樣的 fail‑fast。）

## 接下來看哪裡

- Token lifecycle 與各種 auth flows → [`authentication.md`](./authentication.zh-TW.md)
- Crypto primitives → [`cryptography.md`](./cryptography.zh-TW.md)
- Persistence/EF/PostgreSQL 的細節，摘要於 [`deployment.md`](./deployment.zh-TW.md) 以及該文件中的 migration 清單。
