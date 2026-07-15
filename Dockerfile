# syntax=docker/dockerfile:1
# ─────────────────────────────────────────────────────────────────────────────
# AuthStarter.Api 的多階段建置。
#   build 階段 : 完整 SDK，鎖定還原（--locked-mode）後發佈精簡的 framework-dependent 應用
#   final 階段 : chiseled（distroless 風格）ASP.NET 執行期，以非 root 的 `app` 使用者執行
#
# base image 一律以 digest（@sha256:...）釘死，確保可重現、可稽核、防供應鏈替換；
# digest 由 dependency-upgrade 流程（Dependabot docker 生態）定期更新。
# 取得最新 digest：docker buildx imagetools inspect <image> --format '{{.Manifest.Digest}}'
# ─────────────────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:ea8bde36c11b6e7eec2656d0e59101d4462f6bd630730f2c8201ed0572b295d5 AS build
WORKDIR /src

# 1) 先只複製相依宣告（props/global.json/各 csproj 與 packages.lock.json），讓 restore 層
#    只在相依變動時失效——快取友善（原始碼一改不必整包重抓）。
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/AuthStarter.Domain/AuthStarter.Domain.csproj src/AuthStarter.Domain/packages.lock.json src/AuthStarter.Domain/
COPY src/AuthStarter.Application/AuthStarter.Application.csproj src/AuthStarter.Application/packages.lock.json src/AuthStarter.Application/
COPY src/AuthStarter.Infrastructure/AuthStarter.Infrastructure.csproj src/AuthStarter.Infrastructure/packages.lock.json src/AuthStarter.Infrastructure/
COPY src/AuthStarter.Api/AuthStarter.Api.csproj src/AuthStarter.Api/packages.lock.json src/AuthStarter.Api/
COPY src/AuthStarter.HealthCheck/AuthStarter.HealthCheck.csproj src/AuthStarter.HealthCheck/packages.lock.json src/AuthStarter.HealthCheck/

# 鎖定還原：--locked-mode 在 lockfile 與 csproj 不一致時直接報錯（位元級可重現、防相依漂移）。
RUN dotnet restore src/AuthStarter.Api/AuthStarter.Api.csproj --locked-mode \
 && dotnet restore src/AuthStarter.HealthCheck/AuthStarter.HealthCheck.csproj --locked-mode

# 2) 再複製其餘原始碼並發佈（不再還原；ReadyToRun 關閉以利跨平台可攜）。
#    .editorconfig 必須一起進來：本專案的 analyzer 規則調校與 EF migrations 的 generated_code
#    豁免都在其中，少了它 TreatWarningsAsErrors 會讓編譯失敗。
COPY .editorconfig ./
COPY src/ src/
RUN dotnet publish src/AuthStarter.Api/AuthStarter.Api.csproj \
    -c Release -o /app --no-restore -p:UseAppHost=false
# 健康探針獨立發佈到 /app/healthcheck（供 chiseled 無 shell 的 HEALTHCHECK 呼叫）。
RUN dotnet publish src/AuthStarter.HealthCheck/AuthStarter.HealthCheck.csproj \
    -c Release -o /app/healthcheck --no-restore -p:UseAppHost=false

# ── Runtime ──────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:70d6f993bf715a031f027832a19cfb7f894df66c8b5eb40be0aaee820ad5d119 AS final
WORKDIR /app

# OCI 來源／版本標籤，讓映像可追溯回 commit 與 repo（VERSION/VCS_REF/IMAGE_SOURCE 皆為非機密建置資訊，由 CI 帶入）。
# IMAGE_SOURCE 由 CI 以 GitHub context 自動填入（github.server_url/github.repository），故毋須在此寫死 repo 路徑；
# 預設值僅為本機建置的佔位，正式映像一律帶入真實 repo URL。
ARG VERSION=0.0.0
ARG VCS_REF=unknown
ARG IMAGE_SOURCE=https://github.com/OWNER/REPO
LABEL org.opencontainers.image.title="authstarter-api" \
      org.opencontainers.image.description="AuthStarter — .NET 10 + PostgreSQL auth/crypto backend template" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.revision="${VCS_REF}" \
      org.opencontainers.image.source="${IMAGE_SOURCE}" \
      org.opencontainers.image.licenses="MIT"

# Chiseled 映像已內建非 root 的 `app` 使用者（UID 64198）且預設監聽 8080。
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
USER app

COPY --from=build /app .

# Chiseled 無 shell／curl，故以隨映像發佈的自包含探針（healthcheck.dll）檢查就緒端點。
# Docker HEALTHCHECK 反映「就緒」（會檢查 Postgres）；K8s 應改用分離探針——liveness 打
# /health/live（避免 DB 抖動誤殺）、readiness 打 /health/ready（見 README 部署章節）。
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD ["dotnet", "/app/healthcheck/healthcheck.dll"]

# exec form：dotnet 直接成為 PID 1，能收到 SIGTERM；ASP.NET Core 預設據此優雅關閉
# （停收新請求 → 排空在途 → 關連線池）。
ENTRYPOINT ["dotnet", "AuthStarter.Api.dll"]
