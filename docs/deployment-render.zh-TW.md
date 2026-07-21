# 在 Render（免費層）部署公開 demo

> 🌐 [English](./deployment-render.md) · **繁體中文**

> 一步一步把 AuthStarter 跑成一個**公開、可直接試玩的 demo**：使用
> [Render](https://render.com) 免費層 + 免費的 [Neon](https://neon.tech) PostgreSQL + 免費的
> SMTP 供應商。藍圖在 [`render.yaml`](../render.yaml)。
> ← 回到 [README](../README.zh-TW.md) · 正式環境等級的維運 → [`deployment.md`](./deployment.zh-TW.md)。

## 最後會得到什麼

| 是什麼 | 在哪裡 |
|---|---|
| API | `https://<service>.onrender.com` |
| **Demo UI**——同源示範主控台（由 `Demo__Ui__Enabled=true` 開啟） | `https://<service>.onrender.com/` |
| **Scalar** API explorer（由 `Docs__Enabled=true` 開啟） | `https://<service>.onrender.com/scalar/v1` |
| OpenAPI 3.1 文件 | `https://<service>.onrender.com/openapi/v1.json` |
| Health 探針 | `/health/live` · `/health/ready` |
| Demo 登入（由 `Demo__SeedUser__*` 建立） | 你設定的 email／密碼 |

> ⚠️ **免費層的取捨（刻意接受）：** web service 在**閒置約 15 分鐘後會休眠**（下一個請求要等最多約
> 1 分鐘才有回應——記得先提醒訪客），Neon 免費層的 compute 也會自動暫停（多加幾秒），而且執行個體只有
> **512 MB RAM**（我們把 Argon2id 成本調低以塞得下——見下文）。這些都不影響被展示的程式路徑本身。

## 0. 前置需求

- 一份 Render 能存取的 GitHub fork/clone。
- 帳號：[Render](https://render.com)、[Neon](https://neon.tech)，以及
  [Resend](https://resend.com) / [Brevo](https://www.brevo.com) 擇一（免費 SMTP）。
- 本機有 `openssl`（Windows 用 Git Bash 即可），用來產生機密。

## 1. 免費 PostgreSQL — Neon

Render 自家的免費 Postgres 30 天後會過期；Neon 免費層不會，所以用 Neon。

1. 建一個 Neon 專案（region 選靠近你的 Render region）。
2. 複製連線資訊並組成 **ADO.NET / Npgsql** 格式的連線字串——Neon 顯示的是 URL 形式
   （`postgres://…`），但 app 吃的是 key/value 形式，且 **TLS 必須維持必要**：

   ```text
   Host=<your-endpoint>.neon.tech;Port=5432;Database=neondb;Username=<user>;Password=<password>;SSL Mode=Require
   ```

   （`SSL Mode=Require` 是 Npgsql 對 `sslmode=require` 的寫法。）
3. 這串在步驟 4 會成為 `ConnectionStrings__Postgres` 機密。

## 2. 免費 SMTP — Resend 或 Brevo

在 Production 若 `Email__Provider=Smtp` 卻沒有 host，app 會**快速失敗**（而 `Logging` 在
Development 之外一律被禁止——它會把確認／重設 token 記進日誌）。把 `Email__Smtp__*` 填好：

> ⚠️ **Render 免費層封鎖出站 SMTP 埠 25/465/587**（2025 年 9 月起，
> [changelog](https://render.com/changelog/free-web-services-will-no-longer-allow-outbound-traffic-to-smtp-ports)）。
> 這個封鎖是**黑洞**式的：連線根本到不了 SMTP 供應商、寄送要等到 SMTP 逾時才失敗，而且——因為
> 寄信刻意採盡力而為語意——**註冊照樣回 200**。痕跡是 Render 日誌裡重複出現的 `Failed to send`
> 錯誤（outbox 帶退避重試，最後以 `Giving up on a … email after 5 attempts.` 收尾）。請改用供應商的**替代埠**（Resend `2587`、Brevo `2525`——STARTTLS 語意與 587 相同）；
> blueprint 出廠就是這樣設定的。

| | **Resend** | **Brevo** |
|---|---|---|
| `Email__Smtp__Host` | `smtp.resend.com` | `smtp-relay.brevo.com` |
| `Email__Smtp__Port` | `2587`（**不是** `587`——被封鎖，見上方說明） | `2525`（**不是** `587`——被封鎖，見上方說明） |
| `Email__Smtp__UseStartTls` | `true` | `true` |
| `Email__Smtp__UserName` | `resend`（就是這個字面值） | 你的 Brevo 登入 email |
| `Email__Smtp__Password` | 一把 Resend API key | 一把 Brevo SMTP key |
| `Email__FromAddress` | 你在 Resend 已驗證網域下的寄件者 | 已驗證的寄件者 |

> ⚠️ **`onboarding@resend.dev` 是沙盒寄件者**：Resend 只會把它投遞到 **Resend 帳號持有者本人的
> 信箱**——寄給任何其他收件者都會在寄送當下被拒（同樣被靜默吞掉）。拿來對自己的信箱做第一次
> 冒煙測試可以；對公開 demo 毫無用處。要讓任意訪客收到確認信，請在 Resend 驗證一個網域
>（加幾筆 DNS 紀錄即可），並把 `Email__FromAddress` 改成該網域下的寄件者。

## 3. 產生三把必要金鑰

指令與[快速開始](../README.zh-TW.md#-快速開始)相同；缺任何一把或格式不對，app 會快速失敗
（JWT key 必須能 base64 解碼成 ≥ 32 bytes）：

```bash
openssl rand -base64 48   # → Jwt__SigningKey
openssl rand -base64 32   # → Crypto__Keys__k1
openssl rand -base64 32   # → Crypto__BlindIndexKey
```

同時把 demo 帳號想好：`Demo__SeedUser__Email`，以及一組通過 Identity 密碼政策的
`Demo__SeedUser__Password`（**≥ 12 個字元**；否則 seed 會快速失敗）。

## 4. 部署到 Render — 藍圖

1. Render dashboard → **New → Blueprint** → 選你的 fork。Render 會讀
   [`render.yaml`](../render.yaml)：一個用現成 [`Dockerfile`](../Dockerfile) 建置的 Docker web
   service、`plan: free`、`healthCheckPath: /health/ready`（既有的 readiness 端點——部署要等
   Postgres 可連才會上線）。
2. Render 會逐一詢問每個 `sync: false` 機密：`ConnectionStrings__Postgres`、`Jwt__SigningKey`、
   `Crypto__Keys__k1`、`Crypto__BlindIndexKey`、`Email__Smtp__Password`、`Demo__SeedUser__Password`。
3. 首次部署後，若你的 service 名稱與預設不同，把兩個 `← your Render URL` 佔位
   （`App__PublicBaseUrl`、`Jwt__Issuer`）與 `Passkey__ServerDomain` 換成實際的 `onrender.com` 主機名。

藍圖開啟的旗標（在 app 內全部預設關閉）：

| 變數 | 為什麼 |
|---|---|
| `Docs__Enabled=true` | 在 Production 也開啟 OpenAPI + Scalar（文件預設僅限 dev） |
| `Demo__Ui__Enabled=true` | 在 `/` 供應同源 demo UI（`wwwroot/`）——在瀏覽器裡實際操作註冊／登入／2FA／passkey／加密筆記；必須同源，因為 WebAuthn challenge 存在 cookie 裡 |
| `Demo__SeedUser__Enabled=true` | 啟動時冪等地建立一個信箱已確認的 demo 帳號——且每次開機**重置訪客的變更**（還原設定檔密碼、關閉 2FA、移除 passkey），共享的 demo 登入永遠不會被玩壞 |
| `DataProtection__PersistKeysToDatabase=true` | 否則免費層的頻繁重啟會使未使用的信件連結／進行中的 passkey 流程失效（需要 migration #7，見步驟 5） |

### 在 Render 反向代理後面 — forwarded headers

`ForwardedHeaders__KnownNetworks__0=10.0.0.0/8` 信任 Render 的內部代理網段——與
[`.env.example`](../.env.example) 記載的 `ForwardedHeaders__KnownProxies__0` /
`KnownNetworks__0` 是同一套機制。這件事重要兩次：

- **HTTPS**：Render 在邊緣終結 TLS。若不信任代理，`X-Forwarded-Proto` 會被忽略、app 看到的是
  `http`，`UseHttpsRedirection` 就會把每個請求捲進重導迴圈。
- **限流**：per-IP 的 partition key 來自還原後的 client IP；不信任代理時，所有訪客會共用代理
  IP 的同一個 bucket。

### 512 MB RAM — Argon2id 調參

預設的 Argon2id 成本（`m=64 MiB, t=3`）是為真正的伺服器設定的；在 512 MB 的執行個體上，幾個
並發登入就會 OOM（記憶體算式見 [`deployment.md`](./deployment.zh-TW.md)）。藍圖用既有的調校
參數降到 OWASP 認可的替代組合：

```text
Crypto__PasswordHashing__MemorySizeKib=19456   # 19 MiB
Crypto__PasswordHashing__Iterations=2
```

因為儲存的是完整的 PHC 字串，任何以不同參數產生的雜湊都會在下次成功登入時**透明地
rehash**——不需要資料遷移。

## 5. 套用 migration（免費層沒有 shell）

Production **絕不在啟動時遷移**（刻意如此——見
[`deployment.md`](./deployment.zh-TW.md#部署模型--遷移但不搶跑)），而 Render 免費層沒有
SSH/shell、也沒有 `preDeployCommand`。兩種套用 schema 的方式——都直接打 Neon（它是公網可達的）：

**選項 A — 在你自己的機器上跑 `dotnet ef`**（最簡單）：

```bash
dotnet tool restore
ConnectionStrings__Postgres="Host=…neon.tech;…;SSL Mode=Require" \
  dotnet ef database update --project src/AuthStarter.Infrastructure --startup-project src/AuthStarter.Api
```

（PowerShell：先 `$env:ConnectionStrings__Postgres = "…"`，再跑 `dotnet ef` 那行。）

**選項 B — CI 的 migration bundle**（正式環境等級的路徑）：從 CI 下載 `migration-bundle`
artifact（或本機 `make bundle`），在任一台 linux-x64 機器上執行：

```bash
./migrate --connection "Host=…neon.tech;…;SSL Mode=Require"
```

> 在**付費**的執行個體上，則改把 bundle 接進 Render 的 `preDeployCommand`——這正是本 repo CI
> 所設計的「rollout 之前的單一受控步驟」模型。

請在首次部署完成**之前**把 migration 跑完（demo seed 帳號與持久化的 Data Protection key ring
都需要 schema；DB 不可用時 `/health/ready` 會一直不健康）。

## 6. 驗證

1. `https://<service>.onrender.com/health/ready` → `Healthy`。
2. `/` 能開出 demo UI（`Demo__Ui__Enabled=true` 生效）——用 demo 帳號登入，把註冊／2FA／
   passkey／加密筆記整套流程跑一遍。
3. `/scalar/v1` 能開出互動式文件（`Docs__Enabled=true` 生效）。
4. 用 demo 帳密打 `POST /api/v1/auth/login` → `200` + 一對 token（seed 的帳號信箱已確認，
   不需要跑確認流程）。
5. 日誌（Render dashboard → Logs）首次開機顯示 `Demo seed user created`；之後的重啟顯示
   `Demo seed user already exists; skipping`，若訪客動過帳號（密碼／2FA／passkey）則顯示
   `Demo seed user reset to its known state`——seed 冪等且會自癒。
6. **信件來回測試**——健康檢查涵蓋不到 SMTP，要另外驗證：用一個你自己的全新信箱註冊；
   回應會**立即**回來（信件寫入持久化、靜態加密的 outbox，由背景 dispatcher 送出並帶退避重試
   ——重啟不丟信），確認信應在數秒內寄達。故障特徵（UI 上完全看不出來——寄信刻意採盡力而為語意）：Render 日誌出現
   `Failed to send` 錯誤＝SMTP 出站／憑證壞了；沒有錯誤日誌但也沒收到信＝去 Resend/Brevo
   後台與垃圾郵件匣查。注意：用同一個信箱重複註冊**永遠不會**補寄（防列舉設計）——請改用
   註冊畫面上的「Resend confirmation email」按鈕（或登入頁的「Resend confirmation」入口）。

← 回到 [README](../README.zh-TW.md) · 另見 [`deployment.md`](./deployment.zh-TW.md)、[`configuration.md`](./configuration.zh-TW.md)
