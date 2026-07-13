# Containerization, CI/CD & operations

> 🌐 **English** · [繁體中文](./deployment.zh-TW.md)

> How AuthStarter builds, ships, deploys, and runs in production.
> ← back to the [README](../README.md).

## The container image

A multi‑stage [`Dockerfile`](../Dockerfile):

- **Build stage** `mcr.microsoft.com/dotnet/sdk:10.0`, **runtime stage**
  `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled` — **both pinned by `@sha256:` digest**, not a floating tag,
  so the image is reproducible and supply‑chain‑auditable. (The Dependabot **docker** ecosystem refreshes the
  digests; get the current one with `docker buildx imagetools inspect <image> --format '{{.Manifest.Digest}}'`.)
- **Chiseled + non‑root.** The runtime base has no shell, package manager, or extra userland — a minimal attack
  surface — and the image runs as the built‑in **`app`** user (UID 64198), never root, on the non‑privileged port
  **8080**.
- **Layer‑cached, locked restore.** Only the dependency manifests (`global.json`, the `Directory.*.props`, each
  `.csproj` + `packages.lock.json`) are copied before `dotnet restore --locked-mode`, so the restore layer is
  reused unless dependencies actually change. `--locked-mode` fails if a `packages.lock.json` doesn't match its
  `.csproj` — bit‑for‑bit reproducible, and dependency drift can't sneak in.
- **`.editorconfig` is copied into the build context** before compilation. It carries the analyzer tuning and the
  EF‑migrations `generated_code` exemptions; without it, `TreatWarningsAsErrors` would fail `dotnet publish` inside
  the image even though a local build is green. (Correspondingly, `.dockerignore` must **not** exclude it.)
- **Health probe.** Chiseled has no `curl`, so a tiny dependency‑free console app
  ([`src/AuthStarter.HealthCheck`](../src/AuthStarter.HealthCheck) → `healthcheck.dll`) is published alongside the
  API and used as the Docker `HEALTHCHECK`: it GETs `/health/ready` with a 3 s timeout and exits `0` only on HTTP
  200.
- **Provenance.** OCI `org.opencontainers.image.*` labels are stamped (title, description, version, revision,
  license). `version`/`revision`/`source` are CI build args: the **`source` label is filled automatically** from the
  GitHub repo context (`--build-arg IMAGE_SOURCE=${{ github.server_url }}/${{ github.repository }}`), so it's correct
  for any fork with no manual edit. (The `OWNER/REPO` default only appears on a bare local `docker build`.)
- **Graceful shutdown.** Exec‑form `ENTRYPOINT ["dotnet","AuthStarter.Api.dll"]` makes dotnet PID 1, so it receives
  `SIGTERM` and ASP.NET Core drains in‑flight requests and closes the connection pool cleanly.

The built image is ~64 MiB.

## Local stack — docker‑compose

[`docker-compose.yml`](../docker-compose.yml) is **dev only** (production uses Kubernetes/Helm + the migration
bundle). It runs three services:

| Service | Image | Notes |
|---|---|---|
| `postgres` | `postgres:17` | `pg_isready` healthcheck; named volume; 512 MiB limit |
| `api` | built from `./Dockerfile` | `cap_drop: ALL` + `no-new-privileges`, **1 GiB** limit, `${VAR:?}` secret gates |
| `pgadmin` | `dpage/pgadmin4:latest` | dev convenience only (the one intentionally unpinned tag) |

Two hardening details worth calling out:

- **Runtime hardening:** the API container drops **all** Linux capabilities and forbids privilege escalation — a
  .NET app listening on 8080 needs no capabilities. It stays healthy with `cap_drop: ALL`.
- **Memory sizing & Argon2id:** the API limit is **1 GiB**, not the more obvious 512 MiB. Argon2id uses **64 MiB per
  password hash** (`m=65536`); with a resident baseline of ~150 MiB, a handful of concurrent logins/registrations at
  512 MiB would punch through the limit and trigger a cgroup OOM‑kill → restart loop. 1 GiB holds ~10 concurrent
  hashes. In production, **size to expected concurrency and add a global concurrency gate on the hashing path** (the
  per‑IP rate limit throttles a single source but isn't a global concurrency cap).
- **Secrets** are `${VAR:?...}`‑gated (`Jwt__SigningKey`, `Crypto__Keys__k1`, `Crypto__BlindIndexKey`) — compose
  aborts if they're unset, so nothing runs with a baked‑in placeholder.

## CI/CD — GitHub Actions

[`.github/workflows/ci.yml`](../.github/workflows/ci.yml) runs on push/PR to `main`. The default `GITHUB_TOKEN` is
**`contents: read`** at the top level; write scopes are granted per‑job. Concurrency cancels superseded **PR** runs
but never cancels a `main` validation.

```
build ──┬──▶ test            (coverage ratchet gate; Testcontainers postgres:17)
        ├──▶ image-scan      (docker build → Trivy, fails on HIGH/CRITICAL → SARIF upload)
        └──▶ migration-bundle (self-contained linux-x64 efbundle artifact)
dependency-review  (PR only, fail-on-severity: high)
gitleaks           (full-history secret scan)
```

- **`build`** — `dotnet restore --locked-mode` then `dotnet build -c Release`.
- **`test`** — `bash scripts/coverage.sh` with `COVERAGE_CONFIG=Release`; uploads the coverage report.
- **`image-scan`** — builds the image once and scans it with **Trivy** (`severity HIGH,CRITICAL`,
  `ignore-unfixed`, `exit-code 1`), uploading SARIF to code scanning.
- **`migration-bundle`** — `dotnet ef migrations bundle --self-contained -r linux-x64` → uploaded artifact (the
  gated deploy step; see below).
- **Every third‑party action is pinned to a full commit SHA** (with a version comment), so a compromised or
  retagged action can't silently change behavior.
- **`.github/workflows/codeql.yml`** runs CodeQL (`csharp`, `security-and-quality`) on push/PR **and weekly** to
  catch newly published rules.
- **Dependabot** keeps NuGet (grouped `microsoft` / `testing`), GitHub Actions, and the **docker** base‑image
  digests fresh.

### Branch protection — required checks

For `main`, require these status checks to pass before merge: **`build`**, **`test`** (the coverage gate),
**`image-scan`** (Trivy), **`gitleaks`**, **`dependency-review`**, and **`CodeQL`**. Also require a PR review and a
linear/up‑to‑date branch. That makes "green CI" actually mean "built reproducibly, tested with real Postgres, no
HIGH/CRITICAL image vulns, no leaked secrets, no risky dependency change, no new SAST finding."

## Reproducible builds — NuGet lockfile

`Directory.Build.props` sets `RestorePackagesWithLockFile=true`, so every project has a committed
`packages.lock.json` pinning the **full transitive tree** (exact versions + hashes). The Dockerfile and CI restore
with `--locked-mode`, which fails if a lockfile is out of sync with its `.csproj`. **When you change a package, you
must re‑restore to update the lockfile** or the locked restore will fail.

> **Gotcha that bit this project:** an XML comment in an MSBuild `.props`/`.csproj` must **not** contain a double
> dash `--` (it's illegal inside XML comments). A `--` in `Directory.Build.props` breaks the whole file's parse,
> which blanks out every property (including `TargetFramework`) and fails every project with `NETSDK1013`. Keep
> MSBuild comments `--`‑free.

## Deploy model — migrate without racing

Production **does not migrate on startup.** Multiple replicas calling `Database.Migrate()` at boot would race and
could leave a half‑applied schema. Instead:

1. CI publishes a **self‑contained migration bundle** (`efbundle`, linux‑x64) as an artifact.
2. Deployment runs the bundle as a **single gated step** (one runner, before the app rollout), so the schema change
   is controlled, auditable, and never concurrent.
3. The app rollout then promotes the **same image digest** that was built and scanned in CI — **build once, promote
   the artifact**, never rebuild per environment.

(In Development only, `Program.cs` migrates on startup for convenience.)

### Migration history

| # | Migration | Purpose |
|---|---|---|
| 1 | `InitialCreate` | Identity schema + `refresh_tokens` + `secure_notes`; `citext`, native `note_category` enum, `jsonb` + GIN, UUIDv7 keys, unique `TokenHash` index |
| 2 | `EmailUniqueIndex` | upgrade `EmailIndex` to a **unique** index on `NormalizedEmail` |
| 3 | `AddPasskeys` | Identity **schema v3** `AspNetUserPasskeys` table + tighter column types |
| 4 | `MapNoteCategoryEnum` | no‑op (records the native‑enum model mapping; no schema delta) |
| 5 | `AddSecureNotesKeysetIndex` | composite keyset index `(OwnerId, CreatedAt DESC, Id DESC)`, drops the single‑column owner index |
| 6 | `AddUserProfilePii` | encrypted PII columns + blind‑index + users keyset index `(CreatedAt DESC, Id DESC)` |
| 7 | `AddDataProtectionKeys` | `DataProtectionKeys` table for the optional DB‑persisted Data Protection key ring (`DataProtection:PersistKeysToDatabase`; the table sits unused while the flag is off) |

> Generating passkey (schema‑v3) migrations needs the design‑time factory to supply an `IdentityOptions` with
> `SchemaVersion = Version3` via `UseApplicationServiceProvider` — the base `IdentityDbContext` reads the schema
> version from the application service provider, not a context property. The test fixtures do the same so their
> model matches the v3 snapshot.

## Kubernetes notes

- **Probes:** liveness → **`/health/live`** (process up, runs no checks — a transient DB blip must not get the pod
  killed), readiness → **`/health/ready`** (verifies Postgres, so traffic isn't routed to a pod that can't serve).
- **Secrets** as `Secret`‑backed env vars (or a CSI/KMS driver), never in the image or a ConfigMap.
- **TLS** is typically terminated at the ingress/proxy; the app uses `UseHttpsRedirection` and, in non‑Development,
  emits **HSTS** (`UseHsts` → `Strict-Transport-Security`). It expects `X-Forwarded-*` from the trusted proxy
  (configure `ForwardedHeaders:KnownProxies`/`KnownNetworks` accordingly so the restored scheme is correct). If the
  fronting proxy already sets HSTS, pick one source to avoid a duplicate header.
- **Resources:** set `requests`/`limits` for memory with the Argon2id 64 MiB/hash math above; consider the global
  hashing concurrency gate before scaling login throughput.

← back to the [README](../README.md) · see also [`configuration.md`](./configuration.md), [`testing.md`](./testing.md)
