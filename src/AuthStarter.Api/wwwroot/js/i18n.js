// ─────────────────────────────────────────────────────────────────────────────
// AuthStarter demo UI — minimal i18n layer (vanilla ES module, no build).
//
// Design notes:
// - MESSAGES holds complete per-language dictionaries. Keys map to whole
//   sentences/labels (never fragments glued together), so each translation
//   controls its own word order; dynamic values ride in as {name} params.
// - t(key, params): current language → English fallback → the key itself.
// - applyTranslations(): re-applies every [data-i18n*] element plus <title>,
//   the meta description and <html lang>. English defaults stay baked into
//   index.html so the first paint never flashes empty.
// - translateServerMessage(): the API answers with a fixed set of English
//   sentences (MessageResponse / problem-details titles); they are mapped
//   whole-sentence via an exact-match table. Anything unknown — notably the
//   dynamically composed FluentValidation messages like
//   "'Title' must not be empty." — falls back to the original English text
//   on purpose (documented fallback, better than a broken partial translation).
// - Trade-off: switching language re-translates the static chrome (and any
//   element whose data-i18n key app.js keeps in sync) immediately; content
//   already rendered by JS (lists, transient messages) keeps its original
//   language until the next render. Acceptable for a demo console.
// - data-i18n-html is reserved for rich-text blocks (inline <strong>/<a>/<code>)
//   whose values come exclusively from the trusted dictionaries below — user
//   input never flows through it (the textContent-only rule is about user data).
// - This module must not import api.js/app.js (they import us — the dependency
//   graph stays acyclic).
// ─────────────────────────────────────────────────────────────────────────────

const LANG_STORAGE_KEY = "authstarter.demo.lang";
const SUPPORTED_LANGS = ["en", "zh-TW"];

export const MESSAGES = {
  en: {
    "app.title": "AuthStarter — demo console",
    "app.meta-description": "AuthStarter demo console — try register, login, TOTP 2FA, passkeys and AES-256-GCM encrypted notes against the live API.",
    "app.skip-link": "Skip to main content",
    "app.brand-tag": "demo console",
    // The toggle always shows the language you would switch TO.
    "lang.toggle-label": "中文",
    // Accessible name starts with the visible text (WCAG 2.5.3 Label in Name)
    // so voice-control users can say "click 中文".
    "lang.toggle-aria": "中文 — switch the interface to Traditional Chinese",

    "common.email": "Email",
    "common.password": "Password",
    "common.cancel": "Cancel",
    "common.back-to-signin": "Back to sign in",
    "common.go-to-signin": "Go to sign in",
    "common.loading": "Loading…",
    "common.yes": "Yes",
    "common.no": "No",
    "common.enabled": "Enabled",
    "common.off": "Off",
    "common.remove": "Remove",
    "common.optional": "(optional)",

    "signin.title": "Sign in",
    "signin.lead": "Every control on this page calls the real API — JWT access tokens, rotating refresh tokens, TOTP 2FA, passkeys and field-level encryption, live.",
    "signin.submit": "Sign in",
    "signin.demo-btn": "Use the demo account",
    "signin.or": "or",
    "signin.passkey-btn": "Sign in with a passkey",
    "signin.passkey-hint": "Usernameless by default — leave the email field empty and pick a discoverable credential, or fill it in to hint which passkey to use.",
    "signin.create-account": "Create an account",
    "signin.forgot": "Forgot password?",
    "signin.resend": "Resend confirmation",
    "signin.signed-out": "You have been signed out.",

    "tfa.title": "Two-factor verification",
    "tfa.lead": "Password accepted — this account has TOTP 2FA enabled, so the login is two-stage. The server issued a short-lived MFA token instead of real tokens.",
    "tfa.label-code": "6-digit authenticator code",
    "tfa.label-recovery": "Recovery code (like XXXXX-XXXXX)",
    "tfa.use-recovery": "Use a recovery code instead",
    "tfa.submit": "Verify & sign in",
    "tfa.expires-label": "MFA token expires in",
    "tfa.challenge-expired": "The two-factor challenge has expired — please sign in again.",
    "tfa.challenge-looks-expired": "The challenge looks expired — if your code is rejected, cancel and sign in again.",

    "register.title": "Create an account",
    "register.lead": "Registration sends a real confirmation email; unconfirmed accounts cannot sign in.",
    "register.password-hint": "At least 12 characters (hashed with Argon2id, never stored in plaintext).",
    "register.submit": "Register",
    "register.done-hint": "The response is intentionally the same whether or not the email already exists (anti-enumeration), and re-submitting the register form never re-sends. No email after a minute? Check your spam folder, then use “Resend confirmation email” — or just sign in with the demo account. (Local dev uses the Logging provider: the link lands in the server log instead.)",
    "register.resend-btn": "Resend confirmation email",

    "forgot.title": "Forgot password",
    "forgot.lead": "A reset link (valid for one hour) is emailed if the account exists — the response never reveals whether it does.",
    "forgot.submit": "Send reset link",

    "resend.title": "Resend confirmation email",
    "resend.lead": "Unconfirmed accounts cannot sign in. Enter your email and a fresh confirmation link is sent if the account exists and is not confirmed yet — the response never reveals which.",
    "resend.submit": "Send confirmation link",

    "reset.title": "Reset your password",
    "reset.new-password": "New password",
    "reset.password-hint": "At least 12 characters. On success every existing refresh token for the account is revoked.",
    "reset.submit": "Set new password",
    "reset.link-incomplete": "This reset link is incomplete — please use the link from the email.",

    "confirm.title": "Email confirmation",
    "confirm.in-progress": "Confirming your email address…",
    "confirm.link-incomplete": "This confirmation link is incomplete — please use the link from the email.",

    "dash.signed-in-as": "Signed in as",
    "dash.signout": "Sign out",

    "profile.title": "Profile",
    "profile.email-confirmed": "Email confirmed",
    "profile.two-factor": "Two-factor",
    "profile.roles": "Roles",
    "profile.created": "Created",
    "profile.hint": "Full name / date of birth (not shown here) are stored AES-256-GCM-encrypted with a blind index for exact-match lookups.",

    "session.title": "Session & tokens",
    "session.access-token": "Access token",
    "session.expires-in": "Expires in",
    "session.refresh-token": "Refresh token",
    "session.countdown-aria": "Access token time remaining",
    "session.refresh-btn": "Refresh tokens",
    "session.refreshed": "Tokens refreshed — note the refresh token changed: it was rotated and the old one revoked.",
    "session.expired-press-refresh": "expired — press “Refresh tokens”",
    "session.expired": "Your session has expired — please sign in again.",
    "session.hint": "Each refresh <strong>rotates</strong> the refresh token; reusing a revoked one trips reuse detection and revokes the whole token family.",

    "tfa.card-title": "Two-factor (TOTP)",
    "tfa.status-label": "Status:",
    "tfa.enable-btn": "Enable 2FA",
    "tfa.qr-aria": "QR code for the authenticator enrollment (otpauth URI)",
    "tfa.qr-caption": "Scan with any authenticator app (or add the key manually).",
    "tfa.shared-key": "Shared key",
    "tfa.confirm-code-label": "Code from your authenticator app",
    "tfa.confirm-btn": "Confirm & enable",
    "tfa.recovery-heading": "2FA is enabled. Save these one-time recovery codes now — the server stores only hashes and can never show them again:",
    "tfa.disable-code-label": "TOTP or recovery code",
    "tfa.disable-btn": "Disable 2FA",
    "tfa.card-hint": "Once enabled, password sign-in becomes two-stage: password → short-lived MFA token → TOTP/recovery code → tokens.",
    "tfa.badge-enabled": "enabled",
    "tfa.badge-off": "off",
    "tfa.recovery-left-one": "· 1 recovery code left",
    "tfa.recovery-left-other": "· {count} recovery codes left",

    "passkey.card-title": "Passkeys (WebAuthn)",
    "passkey.list-aria": "Registered passkeys",
    "passkey.name-label": "Name for the new passkey",
    "passkey.name-placeholder": "e.g. This laptop",
    "passkey.register-btn": "Register a passkey",
    "passkey.card-hint": "The WebAuthn challenge lives in a same-origin cookie — which is exactly why this demo UI is served by the API itself instead of a cross-origin SPA. Passkey login counts as strong, phishing-resistant authentication and skips 2FA.",
    "passkey.empty": "No passkeys yet — register one below, then sign out and try “Sign in with a passkey”.",
    "passkey.unnamed": "(unnamed passkey)",
    "passkey.added": "added {date}",
    "passkey.synced": "synced/backed up",
    "passkey.remove-aria": "Remove passkey {name}",
    "passkey.confirm-remove": "Confirm remove",
    "passkey.removed": "Passkey {name} removed.",
    "passkey.registered-next": "Sign out and try “Sign in with a passkey”.",
    "passkey.prompt-cancelled": "The passkey prompt was cancelled or timed out.",
    "passkey.already-registered": "This authenticator already has a passkey for this account.",
    "passkey.webauthn-unsupported": "This browser does not support WebAuthn.",
    "passkey.webauthn-unsupported-register": "This browser does not support WebAuthn — passkey registration is unavailable.",
    "passkey.webauthn-unsupported-hint": "This browser does not support WebAuthn passkeys.",

    "notes.card-title": "Secure notes",
    "notes.callout": "Note content is encrypted <strong>at rest with AES-256-GCM</strong> (envelope encryption, per-field AAD binding) — the database only ever sees ciphertext. What you read back below has been decrypted on the server for you, the verified owner.",
    "notes.title-label": "Title",
    "notes.content-label": "Content",
    "notes.encrypted-at-rest": "(encrypted at rest)",
    "notes.category-label": "Category",
    "notes.tags-label": "Tags",
    "notes.tags-optional": "(comma-separated, optional)",
    "notes.tags-placeholder": "demo, secrets",
    "notes.create-btn": "Create encrypted note",
    "notes.your-notes": "Your notes",
    "notes.list-aria": "Your notes",
    "notes.load-more": "Load more",
    "notes.empty": "No notes yet — create your first one on the left.",
    "notes.created": "created {date}",
    "notes.created-msg": "Note created — its content was AES-256-GCM-encrypted before it touched the database.",

    // Note categories are an API enum ("Personal"…); values stay English on the
    // wire — only their display labels are localized.
    "category.Personal": "Personal",
    "category.Work": "Work",
    "category.Finance": "Finance",
    "category.Other": "Other",

    "token.length": "({count} chars)",

    "api.rate-limited": "Too many requests — the auth endpoints are rate limited. Wait a minute and try again.",
    "api.timeout": "The request timed out — the free-tier server may be waking up. Please try again.",
    "api.network-error": "Could not reach the server — check your connection and try again.",
    "api.request-failed": "Request failed (HTTP {status}).",

    "footer.p1": 'This is the <strong>demo UI</strong> of <a href="https://github.com/maplestartend/authstarter" rel="noopener">AuthStarter</a> — an API-first .NET 10 + PostgreSQL authentication template. The UI is a hand-written static page served by the API itself (same origin, no build step, no CDN). Prefer raw HTTP? Open the <a href="/scalar/v1">interactive API reference</a>.',
    "footer.p2": 'QR rendering by <a href="https://github.com/kazuhikoarase/qrcode-generator" rel="noopener">qrcode-generator</a> (MIT, vendored). Tokens are kept in <code>sessionStorage</code> for demo transparency — a production SPA would keep them in memory behind a BFF.',
  },

  "zh-TW": {
    "app.title": "AuthStarter — demo 主控台",
    "app.meta-description": "AuthStarter demo 主控台——直接對真實 API 體驗註冊、登入、TOTP 2FA、passkey 與 AES-256-GCM 加密筆記。",
    "app.skip-link": "跳至主要內容",
    "app.brand-tag": "demo 主控台",
    "lang.toggle-label": "EN",
    "lang.toggle-aria": "EN — 將介面切換為英文",

    "common.email": "電子郵件",
    "common.password": "密碼",
    "common.cancel": "取消",
    "common.back-to-signin": "返回登入",
    "common.go-to-signin": "前往登入",
    "common.loading": "載入中…",
    "common.yes": "是",
    "common.no": "否",
    "common.enabled": "已啟用",
    "common.off": "未啟用",
    "common.remove": "移除",
    "common.optional": "（選填）",

    "signin.title": "登入",
    "signin.lead": "本頁每一個操作都會呼叫真實 API——JWT access token、輪替式 refresh token、TOTP 2FA、passkey 與欄位級加密，全部即時運作。",
    "signin.submit": "登入",
    "signin.demo-btn": "使用 demo 帳號",
    "signin.or": "或",
    "signin.passkey-btn": "使用 passkey 登入",
    "signin.passkey-hint": "預設為 usernameless——信箱欄位留空即可選取 discoverable credential，或填入信箱以提示要使用哪一組 passkey。",
    "signin.create-account": "建立帳號",
    "signin.forgot": "忘記密碼？",
    "signin.resend": "重寄確認信",
    "signin.signed-out": "你已成功登出。",

    "tfa.title": "雙因素驗證",
    "tfa.lead": "密碼驗證通過——此帳號已啟用 TOTP 2FA，因此登入分為兩階段。伺服器發出的是短效 MFA token，而非正式 token。",
    "tfa.label-code": "驗證器 app 的 6 位數驗證碼",
    "tfa.label-recovery": "Recovery code（格式如 XXXXX-XXXXX）",
    "tfa.use-recovery": "改用 recovery code",
    "tfa.submit": "驗證並登入",
    "tfa.expires-label": "MFA token 剩餘有效時間",
    "tfa.challenge-expired": "此次雙因素驗證已過期——請重新登入。",
    "tfa.challenge-looks-expired": "驗證挑戰看起來已過期——若驗證碼被拒絕，請取消並重新登入。",

    "register.title": "建立帳號",
    "register.lead": "註冊會寄出真實的確認信；未確認的帳號無法登入。",
    "register.password-hint": "至少 12 個字元（以 Argon2id 雜湊，絕不以明文儲存密碼）。",
    "register.submit": "註冊",
    "register.done-hint": "無論信箱是否已存在，回應內容都刻意保持一致（anti-enumeration 反列舉），且重複送出註冊表單並不會重寄。等了一分鐘還沒收到信？請先檢查垃圾郵件匣，再使用「重寄確認信」——或直接以 demo 帳號登入。（本機開發使用 Logging 提供者：連結會出現在伺服器 log，而非信箱。）",
    "register.resend-btn": "重寄確認信",

    "forgot.title": "忘記密碼",
    "forgot.lead": "若帳號存在，將寄出重設連結（一小時內有效）——回應不會透露帳號是否存在。",
    "forgot.submit": "寄送重設連結",

    "resend.title": "重寄確認信",
    "resend.lead": "未確認的帳號無法登入。輸入你的信箱，若帳號存在且尚未確認，將寄出新的確認連結——回應不會透露屬於哪一種情形。",
    "resend.submit": "寄送確認連結",

    "reset.title": "重設密碼",
    "reset.new-password": "新密碼",
    "reset.password-hint": "至少 12 個字元。重設成功後，該帳號所有既有的 refresh token 都會被撤銷。",
    "reset.submit": "設定新密碼",
    "reset.link-incomplete": "此重設連結不完整——請使用信件中的連結。",

    "confirm.title": "信箱確認",
    "confirm.in-progress": "正在確認你的電子郵件地址…",
    "confirm.link-incomplete": "此確認連結不完整——請使用信件中的連結。",

    "dash.signed-in-as": "已登入帳號",
    "dash.signout": "登出",

    "profile.title": "個人資料",
    "profile.email-confirmed": "信箱已確認",
    "profile.two-factor": "雙因素驗證",
    "profile.roles": "角色",
    "profile.created": "建立時間",
    "profile.hint": "全名／出生日期（此處未顯示）以 AES-256-GCM 加密儲存，並建立 blind index 以支援精確比對查詢。",

    "session.title": "工作階段與 token",
    "session.access-token": "Access token",
    "session.expires-in": "剩餘時間",
    "session.refresh-token": "Refresh token",
    "session.countdown-aria": "Access token 剩餘時間",
    "session.refresh-btn": "換發 token",
    "session.refreshed": "Token 已換發——注意 refresh token 已經改變：舊的已被輪替並撤銷。",
    "session.expired-press-refresh": "已過期——請按「換發 token」",
    "session.expired": "你的工作階段已過期——請重新登入。",
    "session.hint": "每次換發都會<strong>輪替</strong> refresh token；重複使用已撤銷的 token 會觸發重用偵測，並撤銷整個 token family。",

    "tfa.card-title": "雙因素驗證（TOTP）",
    "tfa.status-label": "狀態：",
    "tfa.enable-btn": "啟用 2FA",
    "tfa.qr-aria": "驗證器註冊用 QR code（otpauth URI）",
    "tfa.qr-caption": "以任一驗證器 app 掃描（或手動輸入金鑰）。",
    "tfa.shared-key": "共用金鑰",
    "tfa.confirm-code-label": "驗證器 app 顯示的驗證碼",
    "tfa.confirm-btn": "確認並啟用",
    "tfa.recovery-heading": "2FA 已啟用。請立即保存這些一次性 recovery code——伺服器只儲存雜湊值，之後無法再次顯示：",
    "tfa.disable-code-label": "TOTP 或 recovery code",
    "tfa.disable-btn": "停用 2FA",
    "tfa.card-hint": "啟用後，密碼登入即改為兩階段：密碼 → 短效 MFA token → TOTP／recovery code → 正式 token。",
    "tfa.badge-enabled": "已啟用",
    "tfa.badge-off": "未啟用",
    "tfa.recovery-left-one": "· 剩餘 1 組 recovery code",
    "tfa.recovery-left-other": "· 剩餘 {count} 組 recovery code",

    "passkey.card-title": "Passkey（WebAuthn）",
    "passkey.list-aria": "已註冊的 passkey",
    "passkey.name-label": "新 passkey 的名稱",
    "passkey.name-placeholder": "例如：這台筆電",
    "passkey.register-btn": "註冊 passkey",
    "passkey.card-hint": "WebAuthn challenge 存放在同源 cookie——這正是本 demo UI 由 API 自身提供、而非跨來源 SPA 的原因。Passkey 登入屬於強式、抗釣魚的驗證，因此可略過 2FA。",
    "passkey.empty": "尚未註冊任何 passkey——請在下方註冊一組，然後登出試試「使用 passkey 登入」。",
    "passkey.unnamed": "（未命名 passkey）",
    "passkey.added": "新增於 {date}",
    "passkey.synced": "已同步／備份",
    "passkey.remove-aria": "移除 passkey {name}",
    "passkey.confirm-remove": "確認移除",
    "passkey.removed": "Passkey {name} 已移除。",
    "passkey.registered-next": "登出後試試「使用 passkey 登入」。",
    "passkey.prompt-cancelled": "Passkey 提示視窗已被取消或逾時。",
    "passkey.already-registered": "這個驗證器已為此帳號註冊過 passkey。",
    "passkey.webauthn-unsupported": "此瀏覽器不支援 WebAuthn。",
    "passkey.webauthn-unsupported-register": "此瀏覽器不支援 WebAuthn——無法註冊 passkey。",
    "passkey.webauthn-unsupported-hint": "此瀏覽器不支援 WebAuthn passkey。",

    "notes.card-title": "加密筆記",
    "notes.callout": "筆記內容以 <strong>AES-256-GCM</strong> 靜態加密（envelope encryption、逐欄位 AAD 綁定）——資料庫自始至終只看得到密文。下方讀回的內容，是伺服器為通過驗證的擁有者（你）解密後的結果。",
    "notes.title-label": "標題",
    "notes.content-label": "內容",
    "notes.encrypted-at-rest": "（靜態加密儲存）",
    "notes.category-label": "分類",
    "notes.tags-label": "標籤",
    "notes.tags-optional": "（逗號分隔，選填）",
    "notes.tags-placeholder": "demo, 機密",
    "notes.create-btn": "建立加密筆記",
    "notes.your-notes": "你的筆記",
    "notes.list-aria": "你的筆記",
    "notes.load-more": "載入更多",
    "notes.empty": "尚無筆記——請在左側建立第一則。",
    "notes.created": "建立於 {date}",
    "notes.created-msg": "筆記已建立——內容在寫入資料庫前已以 AES-256-GCM 加密。",

    "category.Personal": "個人",
    "category.Work": "工作",
    "category.Finance": "財務",
    "category.Other": "其他",

    "token.length": "（{count} 個字元）",

    "api.rate-limited": "請求次數過多——驗證端點設有速率限制，請稍候一分鐘再試。",
    "api.timeout": "請求逾時——免費方案伺服器可能正在喚醒中，請再試一次。",
    "api.network-error": "無法連線到伺服器——請檢查網路後再試一次。",
    "api.request-failed": "請求失敗（HTTP {status}）。",

    "footer.p1": '這是 <a href="https://github.com/maplestartend/authstarter" rel="noopener">AuthStarter</a> 的 <strong>demo UI</strong>——一套 API-first 的 .NET 10 + PostgreSQL 驗證模板。本頁為手寫靜態頁面，由 API 自身提供（同源、無建置步驟、無 CDN）。偏好直接發 HTTP？請開啟<a href="/scalar/v1">互動式 API 參考文件</a>。',
    "footer.p2": 'QR code 由 <a href="https://github.com/kazuhikoarase/qrcode-generator" rel="noopener">qrcode-generator</a>（MIT，隨附於專案）繪製。為了讓 demo 過程透明，token 存放於 <code>sessionStorage</code>——正式環境的 SPA 應改將其保存在記憶體中並置於 BFF 之後。',
  },
};

// ── Server-message table ─────────────────────────────────────────────────────
// Exact-match map of every fixed English sentence the API can surface in this
// UI (MessageResponse bodies and problem-details titles collected from
// src/AuthStarter.Api/Controllers + Application/Infrastructure error catalogs).
// Unknown sentences (dynamic validation messages, future additions) fall back
// to the original English text.

const SERVER_MESSAGES = {
  // Neutral anti-enumeration responses (keep the deliberately vague tone).
  "If the email address is available, we've sent a confirmation link. Please check your inbox.":
    { "zh-TW": "若此電子郵件地址可以使用，我們已寄出確認連結，請檢查你的收件匣。" },
  "If the email address is registered and not yet confirmed, a new confirmation link has been sent.":
    { "zh-TW": "若此電子郵件地址已註冊且尚未確認，已寄出新的確認連結。" },
  "If an account exists for that email address, a password reset link has been sent.":
    { "zh-TW": "若該電子郵件地址存在對應帳號，已寄出密碼重設連結。" },

  // Success messages.
  "Your email has been confirmed. You can now sign in.":
    { "zh-TW": "你的信箱已完成確認，現在可以登入了。" },
  "Your password has been reset. You can now sign in with your new password.":
    { "zh-TW": "你的密碼已重設，現在可以使用新密碼登入。" },
  "Two-factor authentication has been disabled.":
    { "zh-TW": "雙因素驗證已停用。" },
  "Passkey registered.": { "zh-TW": "Passkey 已註冊。" },
  "Passkey renamed.": { "zh-TW": "Passkey 已重新命名。" },
  "Passkey removed.": { "zh-TW": "Passkey 已移除。" },

  // Auth / token errors (problem-details titles).
  "Invalid email or password.": { "zh-TW": "電子郵件或密碼錯誤。" },
  "The confirmation link is invalid or has expired.": { "zh-TW": "確認連結無效或已過期。" },
  "The password reset link is invalid or has expired.": { "zh-TW": "密碼重設連結無效或已過期。" },
  "An account with this email already exists.": { "zh-TW": "此電子郵件已註冊過帳號。" },
  "The two-factor session is invalid or has expired.": { "zh-TW": "雙因素驗證工作階段無效或已過期。" },
  "Refresh token is invalid.": { "zh-TW": "Refresh token 無效。" },
  "Refresh token has been revoked.": { "zh-TW": "Refresh token 已被撤銷。" },
  "Refresh token has expired.": { "zh-TW": "Refresh token 已過期。" },
  "Refresh token was already rotated by a concurrent request.":
    { "zh-TW": "Refresh token 已被另一個並行請求搶先輪替。" },

  // Two-factor errors.
  "Two-factor authentication is already enabled.": { "zh-TW": "雙因素驗證已經啟用。" },
  "Two-factor authentication is not enabled.": { "zh-TW": "尚未啟用雙因素驗證。" },
  "The verification code is invalid.": { "zh-TW": "驗證碼無效。" },

  // Passkey errors.
  "The passkey could not be registered.": { "zh-TW": "無法註冊這組 passkey。" },
  "Passkey authentication failed.": { "zh-TW": "Passkey 驗證失敗。" },
  "Passkey not found.": { "zh-TW": "找不到這組 passkey。" },
  "The passkey could not be saved.": { "zh-TW": "無法儲存這組 passkey。" },

  // Misc resource errors.
  "User not found.": { "zh-TW": "找不到使用者。" },
  "User profile not found.": { "zh-TW": "找不到使用者個人資料。" },
  "The pagination cursor is invalid.": { "zh-TW": "分頁 cursor 無效。" },
  "Note not found.": { "zh-TW": "找不到這則筆記。" },
  "An unexpected error occurred.": { "zh-TW": "發生未預期的錯誤。" },
};

// ── Language state ───────────────────────────────────────────────────────────

let activeLang = null;

/** Current UI language: stored choice, else browser preference, else English. */
export function currentLang() {
  if (activeLang) return activeLang;
  let stored = null;
  try {
    stored = localStorage.getItem(LANG_STORAGE_KEY);
  } catch {
    // Storage may be unavailable (e.g. blocked) — fall through to the default.
  }
  activeLang = SUPPORTED_LANGS.includes(stored)
    ? stored
    : ((navigator.language ?? "").toLowerCase().startsWith("zh") ? "zh-TW" : "en");
  return activeLang;
}

/** Switch language, persist the choice and keep <html lang> in sync. */
export function setLang(lang) {
  activeLang = SUPPORTED_LANGS.includes(lang) ? lang : "en";
  try {
    localStorage.setItem(LANG_STORAGE_KEY, activeLang);
  } catch {
    // Non-fatal: the choice just won't survive a reload.
  }
  document.documentElement.lang = activeLang;
}

// ── Translation lookup ───────────────────────────────────────────────────────

/**
 * Translate a message key with optional {name} interpolation.
 * Fallback chain: current language → English → the key itself (a visible key
 * beats a blank UI and is easy to spot during review).
 */
export function t(key, params) {
  const lang = currentLang();
  let template = MESSAGES[lang]?.[key] ?? MESSAGES.en[key] ?? key;
  if (typeof template !== "string") return key;
  if (params) {
    template = template.replace(/\{(\w+)\}/g, (match, name) =>
      Object.prototype.hasOwnProperty.call(params, name) ? String(params[name]) : match);
  }
  return template;
}

/**
 * Translate one of the API's fixed English sentences whole. Unknown input
 * (dynamic validation errors etc.) is returned unchanged — documented fallback.
 */
export function translateServerMessage(message) {
  if (typeof message !== "string") return message;
  return SERVER_MESSAGES[message]?.[currentLang()] ?? message;
}

// ── DOM application ──────────────────────────────────────────────────────────

/**
 * (Re-)apply translations to the static chrome:
 * - [data-i18n]            → textContent (text-only elements)
 * - [data-i18n-html]       → innerHTML (trusted dictionary rich text ONLY)
 * - [data-i18n-placeholder]→ placeholder attribute
 * - [data-i18n-aria-label] → aria-label attribute
 * plus <title>, the meta description and <html lang>.
 */
export function applyTranslations(root = document) {
  document.documentElement.lang = currentLang();
  document.title = t("app.title");
  document.querySelector('meta[name="description"]')?.setAttribute("content", t("app.meta-description"));
  for (const el of root.querySelectorAll("[data-i18n]")) {
    el.textContent = t(el.dataset.i18n);
  }
  for (const el of root.querySelectorAll("[data-i18n-html]")) {
    // Values come exclusively from the MESSAGES dictionaries above (developer-
    // authored, shipped with the page) — never from user or server input.
    el.innerHTML = t(el.dataset.i18nHtml);
  }
  for (const el of root.querySelectorAll("[data-i18n-placeholder]")) {
    el.setAttribute("placeholder", t(el.dataset.i18nPlaceholder));
  }
  for (const el of root.querySelectorAll("[data-i18n-aria-label]")) {
    el.setAttribute("aria-label", t(el.dataset.i18nAriaLabel));
  }
  // The toggle's visible text is in the OTHER language than the current UI
  // (it shows what you'd switch TO) — mark it so screen readers pronounce
  // "中文" / "EN" in the right language.
  const toggle = document.getElementById("btn-lang-toggle");
  if (toggle) {
    toggle.setAttribute("lang", currentLang() === "zh-TW" ? "en" : "zh-TW");
  }
}
