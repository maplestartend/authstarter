// ─────────────────────────────────────────────────────────────────────────────
// AuthStarter demo UI — main application logic (vanilla ES module, no build).
//
// One static page, several "views" toggled with [hidden]. Every action calls
// the real API under /api/v1 (see js/api.js). Tokens live in sessionStorage
// for demo transparency — a production SPA would keep them in memory behind
// a BFF. User-supplied strings are only ever assigned via textContent
// (never innerHTML) to keep the page XSS-safe.
// ─────────────────────────────────────────────────────────────────────────────

import { api, ApiError } from "./api.js";
import { t, translateServerMessage, currentLang, setLang, applyTranslations } from "./i18n.js";
import {
  parseCreationOptions,
  parseRequestOptions,
  credentialToJSON,
  webauthnSupported,
} from "./passkey.js";

const $ = (id) => document.getElementById(id);

// ── Session state ────────────────────────────────────────────────────────────

const STORAGE_KEY = "authstarter.demo.session";

/** @type {{accessToken:string, accessTokenExpiresAt:string, refreshToken:string, refreshTokenExpiresAt:string}|null} */
let session = null;
/** Transient two-stage-login challenge: { mfaToken, expiresAt }. */
let mfaChallenge = null;
let countdownTimer = null;
let refreshPromise = null;
/** Keyset cursor for the next page of notes; null = no more pages. */
let notesCursor = null;

function loadSession() {
  try {
    session = JSON.parse(sessionStorage.getItem(STORAGE_KEY));
  } catch {
    session = null;
  }
}

function persistSession() {
  if (session) sessionStorage.setItem(STORAGE_KEY, JSON.stringify(session));
  else sessionStorage.removeItem(STORAGE_KEY);
}

function applyTokens(tokens) {
  session = {
    accessToken: tokens.accessToken,
    accessTokenExpiresAt: tokens.accessTokenExpiresAt,
    refreshToken: tokens.refreshToken,
    refreshTokenExpiresAt: tokens.refreshTokenExpiresAt,
  };
  persistSession();
}

/** Single-flight refresh: concurrent 401s share one rotation (rotating twice would trip reuse detection). */
function refreshTokens() {
  refreshPromise ??= api("/auth/refresh", { method: "POST", body: { refreshToken: session.refreshToken } })
    .then((tokens) => {
      applyTokens(tokens);
      // Keep the Session card honest: the displayed pair was just rotated.
      renderTokens();
      return tokens;
    })
    .finally(() => {
      refreshPromise = null;
    });
  return refreshPromise;
}

/** Authenticated call; on 401 refresh once and retry, otherwise bubble the error. */
async function authedApi(path, options = {}) {
  try {
    return await api(path, { ...options, token: session.accessToken });
  } catch (error) {
    if (error instanceof ApiError && error.status === 401 && session?.refreshToken) {
      try {
        await refreshTokens();
      } catch (refreshError) {
        // The refresh token itself is dead (expired / revoked / reuse-detected):
        // the session cannot recover — sign out instead of leaving a dashboard
        // where every button fails with a cryptic refresh-token error.
        if (refreshError instanceof ApiError && (refreshError.status === 401 || refreshError.status === 400)) {
          forceSignOut(t("session.expired"));
        }
        throw refreshError;
      }
      return api(path, { ...options, token: session.accessToken });
    }
    throw error;
  }
}

// ── Small UI helpers ─────────────────────────────────────────────────────────

function showMsg(el, text, ok = false) {
  el.classList.toggle("is-ok", ok);
  // Live regions only announce mutations that happen while the element is in
  // the accessibility tree — un-hide the (empty) region first, fill it on the
  // next frame so screen readers reliably speak the message.
  el.textContent = "";
  el.hidden = false;
  requestAnimationFrame(() => {
    el.textContent = text;
  });
}

function hideMsg(...els) {
  for (const el of els) {
    el.hidden = true;
    el.textContent = "";
  }
}

/** Move focus to an arbitrary element (e.g. a message or panel heading). */
function focusEl(el) {
  el.setAttribute("tabindex", "-1");
  el.focus({ preventScroll: true });
}

/** Disable a button (with a spinner) for the duration of an async task. */
async function withBusy(button, task) {
  if (button) {
    button.disabled = true;
    button.classList.add("is-busy");
    button.setAttribute("aria-busy", "true");
  }
  try {
    return await task();
  } finally {
    if (button) {
      button.disabled = false;
      button.classList.remove("is-busy");
      button.removeAttribute("aria-busy");
    }
  }
}

function submitButtonOf(form) {
  return form.querySelector('button[type="submit"]');
}

// ── Field-level validation errors ────────────────────────────────────────────
// The API returns RFC 9457 ValidationProblemDetails: { errors: { Property: [..] } }.
// Map those property names onto inputs so the message lands next to the field
// (aria-invalid + aria-describedby) instead of only in the form-level box.

const FIELD_MAPS = {
  "form-register": { email: "reg-email", password: "reg-password" },
  "form-note-create": { title: "note-title", content: "note-content", tags: "note-tags" },
  "form-reset": { newpassword: "reset-password" },
  "form-forgot": { email: "forgot-email" },
  "form-resend-standalone": { email: "resend-email" },
};

function fieldErrorElement(input) {
  let el = document.getElementById(`${input.id}-error`);
  if (!el) {
    el = document.createElement("p");
    el.id = `${input.id}-error`;
    el.className = "field-error";
    el.hidden = true;
    input.insertAdjacentElement("afterend", el);
  }
  return el;
}

function clearFieldErrors(formId) {
  for (const inputId of Object.values(FIELD_MAPS[formId] ?? {})) {
    const input = $(inputId);
    input.removeAttribute("aria-invalid");
    const el = document.getElementById(`${inputId}-error`);
    if (el) {
      el.hidden = true;
      el.textContent = "";
      const described = (input.getAttribute("aria-describedby") ?? "")
        .split(/\s+/).filter((id) => id && id !== el.id);
      if (described.length) input.setAttribute("aria-describedby", described.join(" "));
      else input.removeAttribute("aria-describedby");
    }
  }
}

/**
 * Distribute a validation error onto the mapped fields. Returns the first
 * invalid input (so the caller can focus it), or null when nothing matched —
 * the caller then falls back to the form-level message in <paramref>msgEl</paramref>.
 */
function applyFieldErrors(formId, error, msgEl) {
  const map = FIELD_MAPS[formId];
  const errors = error?.problem?.errors;
  if (!map || !errors || typeof errors !== "object") return null;

  let firstInvalid = null;
  const unmatched = [];
  for (const [key, messages] of Object.entries(errors)) {
    const inputId = map[key.toLowerCase()];
    if (!inputId) {
      unmatched.push(...[].concat(messages));
      continue;
    }
    const input = $(inputId);
    input.setAttribute("aria-invalid", "true");
    const el = fieldErrorElement(input);
    el.textContent = [].concat(messages).join(" ");
    el.hidden = false;
    const described = (input.getAttribute("aria-describedby") ?? "").split(/\s+/).filter(Boolean);
    if (!described.includes(el.id)) described.push(el.id);
    input.setAttribute("aria-describedby", described.join(" "));
    firstInvalid ??= input;
  }
  // Anything that didn't map to a field still needs to be visible somewhere.
  if (firstInvalid && unmatched.length) {
    showMsg(msgEl, unmatched.join(" "));
  }
  return firstInvalid;
}

/** Shared catch-path: prefer per-field errors, fall back to the form message. */
function showFormError(formId, error, msgEl) {
  const firstInvalid = applyFieldErrors(formId, error, msgEl);
  if (firstInvalid) {
    firstInvalid.focus();
  } else {
    showMsg(msgEl, translateServerMessage(error.message));
  }
}

function truncateToken(token) {
  if (!token) return "…";
  return token.length <= 28
    ? token
    : `${token.slice(0, 20)}…${token.slice(-6)} ${t("token.length", { count: token.length })}`;
}

function formatDate(value) {
  return value ? new Date(value).toLocaleString(currentLang() === "zh-TW" ? "zh-TW" : "en-US") : "—";
}

/** Display label for an API note-category enum value; unknown values pass through. */
function categoryLabel(category) {
  const key = `category.${category}`;
  const label = t(key);
  return label === key ? category : label;
}

// ── View switching ───────────────────────────────────────────────────────────

const VIEWS = ["signin", "2fa", "register", "forgot", "resend", "reset", "confirm", "dashboard"];

// Transient messages that should not survive leaving-and-re-entering a view.
const VIEW_MSGS = {
  signin: ["signin-msg", "passkey-login-msg"],
  register: ["reg-msg", "resend-msg"],
  forgot: ["forgot-msg", "forgot-done"],
  resend: ["resend-standalone-msg", "resend-standalone-done"],
  "2fa": ["tfa-msg"],
};

// Forms (with field-level error mappings) living inside each view — cleared on
// re-entry together with VIEW_MSGS, so stale red borders don't survive a detour.
const VIEW_FORMS = {
  register: ["form-register"],
  forgot: ["form-forgot"],
  resend: ["form-resend-standalone"],
  reset: ["form-reset"],
};

function show(name, { focusHeading = true } = {}) {
  for (const view of VIEWS) $(`view-${view}`).hidden = view !== name;
  for (const id of VIEW_MSGS[name] ?? []) hideMsg($(id));
  for (const formId of VIEW_FORMS[name] ?? []) clearFieldErrors(formId);
  if (name !== "2fa") stopMfaCountdown();
  // Re-entering the register view restores the form, so a second account can be
  // registered in the same tab (the done-panel otherwise sticks forever).
  if (name === "register") {
    $("form-register").hidden = false;
    $("reg-done").hidden = true;
  }
  // Leaving an email-link landing path (/confirm-email, /reset-password): clean the URL
  // so a reload lands on the normal entry view and the token drops out of the address bar.
  if (location.pathname !== "/" && name !== "confirm" && name !== "reset") {
    history.replaceState(null, "", "/");
  }
  if (focusHeading) {
    const heading = document.querySelector(`#view-${name} h2`);
    if (heading) {
      heading.setAttribute("tabindex", "-1");
      heading.focus();
    }
  }
}

// Any element with [data-view] navigates to that view.
document.addEventListener("click", (event) => {
  const target = event.target.closest("[data-view]");
  if (target) show(target.dataset.view);
});

// ── Header session chip ──────────────────────────────────────────────────────

function setSessionChip(email) {
  $("session-chip").hidden = !email;
  $("session-chip-text").textContent = email ?? "";
}

// ── Language toggle ──────────────────────────────────────────────────────────

$("btn-lang-toggle").addEventListener("click", () => {
  setLang(currentLang() === "zh-TW" ? "en" : "zh-TW");
  // Static chrome (and every element whose data-i18n key we keep in sync)
  // re-translates immediately; content already rendered by JS keeps its
  // language until the next render — see the i18n.js header note.
  applyTranslations();
});

// ── Sign in (email + password, first stage) ─────────────────────────────────

$("form-signin").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("signin-msg");
  hideMsg(msg, $("passkey-login-msg"));
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      const response = await api("/auth/login", {
        method: "POST",
        body: { email: $("signin-email").value.trim(), password: $("signin-password").value },
      });
      $("signin-password").value = "";
      if (response.requiresTwoFactor) {
        mfaChallenge = response.twoFactor;
        $("tfa-expires").dateTime = mfaChallenge.expiresAt;
        $("tfa-code").value = "";
        show("2fa");
        startMfaCountdown();
      } else {
        applyTokens(response.tokens);
        await enterDashboard();
      }
    } catch (error) {
      showMsg(msg, translateServerMessage(error.message));
    }
  });
});

// "Use the demo account" — credentials come from config.js (deploy-time file),
// they are never hardcoded here.
const demoConfig = window.AUTHSTARTER_DEMO_CONFIG ?? {};
if (demoConfig.demoEmail && demoConfig.demoPassword) {
  const demoButton = $("btn-demo-login");
  demoButton.hidden = false;
  demoButton.addEventListener("click", () => {
    $("signin-email").value = demoConfig.demoEmail;
    $("signin-password").value = demoConfig.demoPassword;
    $("form-signin").requestSubmit();
  });
}

// ── Two-factor step (second stage) ───────────────────────────────────────────

$("form-2fa").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("tfa-msg");
  hideMsg(msg);
  if (!mfaChallenge) {
    showMsg(msg, t("tfa.challenge-expired"));
    return;
  }
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      const tokens = await api("/auth/login/2fa", {
        method: "POST",
        body: {
          mfaToken: mfaChallenge.mfaToken,
          code: $("tfa-code").value.trim(),
          isRecoveryCode: $("tfa-recovery").checked,
        },
      });
      mfaChallenge = null;
      applyTokens(tokens);
      await enterDashboard();
    } catch (error) {
      showMsg(msg, translateServerMessage(error.message));
    }
  });
});

// ── MFA challenge countdown ─────────────────────────────────────────────────
// The short-lived MFA token silently expiring while the user hunts for their
// phone is a classic dead end: every retry just burns rate limit. Count down
// visibly — but advisory only: the SERVER is the authority on expiry, so the
// form is never blocked client-side (a device clock that runs fast must not
// lock a perfectly valid challenge out).

let mfaCountdownTimer = null;
/** performance.now()-anchored deadline — immune to wall-clock jumps mid-count. */
let mfaDeadline = null;

function stopMfaCountdown() {
  if (mfaCountdownTimer) {
    clearInterval(mfaCountdownTimer);
    mfaCountdownTimer = null;
  }
  mfaDeadline = null;
}

function startMfaCountdown() {
  stopMfaCountdown();
  // One wall-clock read at receipt (clamped at 0), then monotonic time only.
  mfaDeadline = performance.now() + Math.max(0, new Date(mfaChallenge.expiresAt).getTime() - Date.now());
  tickMfaCountdown();
  mfaCountdownTimer = setInterval(tickMfaCountdown, 1000);
}

function tickMfaCountdown() {
  if (mfaDeadline === null) {
    stopMfaCountdown();
    return;
  }
  const remainingMs = mfaDeadline - performance.now();
  if (remainingMs <= 0) {
    stopMfaCountdown();
    $("tfa-expires").textContent = "00:00";
    // Keep mfaChallenge and the submit button alive: if the token really is
    // expired the server answers with its own error; a skewed clock doesn't.
    showMsg($("tfa-msg"), t("tfa.challenge-looks-expired"));
    return;
  }
  const totalSeconds = Math.floor(remainingMs / 1000);
  const minutes = String(Math.floor(totalSeconds / 60)).padStart(2, "0");
  const seconds = String(totalSeconds % 60).padStart(2, "0");
  $("tfa-expires").textContent = `${minutes}:${seconds}`;
}

// Recovery codes are letters + a dash (XXXXX-XXXXX): switch the label and the
// mobile keyboard along with the checkbox, or phones only offer digits.
$("tfa-recovery").addEventListener("change", (event) => {
  const isRecovery = event.target.checked;
  const label = $("tfa-code-label");
  // Keep the data-i18n key in sync so a language switch re-renders the right label.
  label.dataset.i18n = isRecovery ? "tfa.label-recovery" : "tfa.label-code";
  label.textContent = t(label.dataset.i18n);
  const code = $("tfa-code");
  code.inputMode = isRecovery ? "text" : "numeric";
  code.value = "";
  code.focus();
});

// ── Register ─────────────────────────────────────────────────────────────────

$("form-register").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("reg-msg");
  hideMsg(msg);
  clearFieldErrors("form-register");
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      const response = await api("/auth/register", {
        method: "POST",
        body: { email: $("reg-email").value.trim(), password: $("reg-password").value },
      });
      $("form-register").hidden = true;
      $("reg-done").hidden = false;
      const done = $("reg-done-msg");
      done.textContent = "";
      requestAnimationFrame(() => {
        done.textContent = translateServerMessage(response.message);
      });
      // The form (and the focused submit button) just disappeared — anchor
      // keyboard/screen-reader users on the outcome.
      focusEl(done);
    } catch (error) {
      showFormError("form-register", error, msg);
    }
  });
});

// Recovery path when the confirmation email never arrived (spam, SMTP hiccup):
// re-submitting the register form never re-sends (anti-enumeration short-circuit),
// so the only way to get another email is the resend-confirmation endpoint.
// The response is the same neutral 200 message regardless of account state.
$("btn-resend-confirmation").addEventListener("click", async () => {
  const button = $("btn-resend-confirmation");
  const msg = $("resend-msg");
  hideMsg(msg);
  await withBusy(button, async () => {
    try {
      const response = await api("/auth/resend-confirmation", {
        method: "POST",
        body: { email: $("reg-email").value.trim() },
      });
      showMsg(msg, translateServerMessage(response.message), true);
    } catch (error) {
      showMsg(msg, translateServerMessage(error.message));
    }
  });
  // Disabling the focused button drops focus to <body>; restore it so keyboard
  // users stay where they acted.
  button.focus();
});

// ── Forgot password ──────────────────────────────────────────────────────────

$("form-forgot").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("forgot-msg");
  hideMsg(msg);
  clearFieldErrors("form-forgot");
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      const response = await api("/auth/forgot-password", {
        method: "POST",
        body: { email: $("forgot-email").value.trim() },
      });
      showMsg($("forgot-done"), translateServerMessage(response.message), true);
    } catch (error) {
      showFormError("form-forgot", error, msg);
    }
  });
});

// ── Resend confirmation (standalone view, reachable from sign-in) ────────────

$("form-resend-standalone").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("resend-standalone-msg");
  hideMsg(msg);
  clearFieldErrors("form-resend-standalone");
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      const response = await api("/auth/resend-confirmation", {
        method: "POST",
        body: { email: $("resend-email").value.trim() },
      });
      showMsg($("resend-standalone-done"), translateServerMessage(response.message), true);
    } catch (error) {
      showFormError("form-resend-standalone", error, msg);
    }
  });
});

// ── Email-link landing pages (/confirm-email, /reset-password) ──────────────

async function handleConfirmEmailLanding() {
  show("confirm", { focusHeading: false });
  const params = new URLSearchParams(location.search);
  const userId = params.get("userId");
  const token = params.get("token");
  const msg = $("confirm-msg");
  // The outcome replaces the static "confirming…" text — drop the data-i18n key
  // so a later language switch doesn't revert the element to that text.
  delete msg.dataset.i18n;
  if (!userId || !token) {
    msg.classList.remove("is-info");
    msg.textContent = t("confirm.link-incomplete");
    return;
  }
  try {
    const response = await api("/auth/confirm-email", { method: "POST", body: { userId, token } });
    msg.classList.remove("is-info");
    msg.classList.add("is-ok");
    msg.textContent = translateServerMessage(response.message);
  } catch (error) {
    msg.classList.remove("is-info");
    msg.textContent = translateServerMessage(error.message);
  }
}

function handleResetPasswordLanding() {
  const params = new URLSearchParams(location.search);
  const email = params.get("email");
  const token = params.get("token");
  show("reset", { focusHeading: false });
  const msg = $("reset-msg");
  const valid = Boolean(email && token);
  // The listener is registered unconditionally: without it, submitting falls
  // back to the browser's native GET submit, which would leak the new password
  // into the URL, browser history and server access logs.
  $("form-reset").addEventListener("submit", async (event) => {
    event.preventDefault();
    if (!valid) return;
    hideMsg(msg);
    clearFieldErrors("form-reset");
    await withBusy(submitButtonOf(event.target), async () => {
      try {
        const response = await api("/auth/reset-password", {
          method: "POST",
          body: { email, token, newPassword: $("reset-password").value },
        });
        $("form-reset").hidden = true;
        $("reset-done").hidden = false;
        const done = $("reset-done-msg");
        done.textContent = "";
        requestAnimationFrame(() => {
          done.textContent = translateServerMessage(response.message);
        });
        focusEl(done);
      } catch (error) {
        showFormError("form-reset", error, msg);
      }
    });
  });
  if (!valid) {
    showMsg(msg, t("reset.link-incomplete"));
    $("reset-password").disabled = true;
    submitButtonOf($("form-reset")).disabled = true;
  }
}

// ── Passkey sign-in (usernameless or email-hinted) ───────────────────────────

$("btn-passkey-login").addEventListener("click", async () => {
  const msg = $("passkey-login-msg");
  hideMsg(msg, $("signin-msg"));
  await withBusy($("btn-passkey-login"), async () => {
    try {
      const email = $("signin-email").value.trim() || null;
      // begin: server stores the challenge in a same-origin cookie and returns request options JSON.
      const optionsJson = await api("/auth/passkeys/login/begin", { method: "POST", body: { email } });
      const credential = await navigator.credentials.get({ publicKey: parseRequestOptions(optionsJson) });
      // complete: the API expects credentialJson as a *string* of WebAuthn JSON.
      const tokens = await api("/auth/passkeys/login/complete", {
        method: "POST",
        body: { credentialJson: JSON.stringify(credentialToJSON(credential)) },
      });
      applyTokens(tokens);
      await enterDashboard();
    } catch (error) {
      if (error.name === "NotAllowedError") {
        showMsg(msg, t("passkey.prompt-cancelled"));
      } else {
        showMsg(msg, translateServerMessage(error.message));
      }
    }
  });
});

// ── Dashboard ────────────────────────────────────────────────────────────────

async function enterDashboard({ focusHeading = true } = {}) {
  show("dashboard", { focusHeading });
  hideMsg($("dash-msg"), $("session-msg"), $("tfa-card-msg"), $("passkey-msg"), $("note-msg"));
  renderTokens();
  try {
    const profile = await authedApi("/users/me");
    renderProfile(profile);
    // Independent cards load in parallel; a failure in one doesn't blank the others.
    await Promise.allSettled([loadTwoFactorStatus(), loadPasskeys(), loadNotes()]);
  } catch (error) {
    // Could not even load the profile (e.g. refresh token expired) — back to sign-in.
    forceSignOut(error instanceof ApiError && error.status === 401
      ? t("session.expired")
      : translateServerMessage(error.message));
  }
}

function renderProfile(profile) {
  $("dash-email").textContent = profile.email;
  setSessionChip(profile.email);
  $("profile-email").textContent = profile.email;
  $("profile-confirmed").textContent = profile.emailConfirmed ? t("common.yes") : t("common.no");
  $("profile-2fa").textContent = profile.twoFactorEnabled ? t("common.enabled") : t("common.off");
  $("profile-roles").textContent = profile.roles?.length ? profile.roles.join(", ") : "—";
  $("profile-created").textContent = formatDate(profile.createdAt);
}

// ── Session & tokens card ────────────────────────────────────────────────────

function renderTokens() {
  $("token-access").textContent = truncateToken(session?.accessToken);
  $("token-refresh").textContent = truncateToken(session?.refreshToken);
  startCountdown();
}

function startCountdown() {
  stopCountdown();
  tickCountdown();
  countdownTimer = setInterval(tickCountdown, 1000);
}

function stopCountdown() {
  if (countdownTimer) {
    clearInterval(countdownTimer);
    countdownTimer = null;
  }
}

function tickCountdown() {
  const el = $("token-countdown");
  if (!session) return;
  const remainingMs = new Date(session.accessTokenExpiresAt).getTime() - Date.now();
  if (remainingMs <= 0) {
    el.textContent = t("session.expired-press-refresh");
    el.classList.add("is-expired");
    return;
  }
  const totalSeconds = Math.floor(remainingMs / 1000);
  const minutes = String(Math.floor(totalSeconds / 60)).padStart(2, "0");
  const seconds = String(totalSeconds % 60).padStart(2, "0");
  el.textContent = `${minutes}:${seconds}`;
  el.classList.remove("is-expired");
}

$("btn-refresh").addEventListener("click", async () => {
  const msg = $("session-msg");
  hideMsg(msg);
  await withBusy($("btn-refresh"), async () => {
    try {
      await refreshTokens();
      renderTokens();
      showMsg(msg, t("session.refreshed"), true);
    } catch (error) {
      showMsg(msg, translateServerMessage(error.message));
    }
  });
});

$("btn-signout").addEventListener("click", async () => {
  await withBusy($("btn-signout"), async () => {
    try {
      // Best-effort server-side revocation of the refresh token (idempotent).
      if (session?.refreshToken) {
        await api("/auth/logout", { method: "POST", body: { refreshToken: session.refreshToken } });
      }
    } catch {
      // Ignore — local sign-out proceeds regardless.
    }
    forceSignOut(t("signin.signed-out"), true);
  });
});

/**
 * Wipe every piece of account data out of the dashboard DOM. Without this, the
 * previous user's decrypted note, one-time recovery codes and lists would stay
 * on screen for whoever signs in next in the same tab (hidden !== cleared).
 */
function resetDashboard() {
  $("dash-email").textContent = "…";
  for (const id of ["profile-email", "profile-confirmed", "profile-2fa", "profile-roles", "profile-created"]) {
    $(id).textContent = "…";
  }
  $("token-access").textContent = "…";
  $("token-refresh").textContent = "…";
  const countdown = $("token-countdown");
  countdown.textContent = "…";
  countdown.classList.remove("is-expired");
  hideMsg($("dash-msg"), $("session-msg"), $("tfa-card-msg"), $("passkey-msg"), $("note-msg"));
  const badge = $("tfa-status-badge");
  badge.textContent = "…";
  badge.classList.remove("is-on");
  $("tfa-recovery-left").textContent = "";
  $("tfa-recovery-codes").hidden = true;
  $("tfa-recovery-list").replaceChildren();
  hideEnrollmentPanel();
  $("tfa-enroll-start").hidden = false;
  $("form-tfa-disable").hidden = true;
  $("tfa-disable-code").value = "";
  $("note-list").replaceChildren();
  notesCursor = null;
  $("btn-notes-more").hidden = true;
  const noteEmpty = $("note-empty");
  noteEmpty.dataset.i18n = "common.loading";
  noteEmpty.textContent = t("common.loading");
  noteEmpty.hidden = false;
  $("note-detail").hidden = true;
  $("note-detail-title").textContent = "";
  $("note-detail-meta").textContent = "";
  $("note-detail-content").textContent = "";
  $("passkey-list").replaceChildren();
  const passkeyEmpty = $("passkey-empty");
  passkeyEmpty.dataset.i18n = "common.loading";
  passkeyEmpty.textContent = t("common.loading");
  passkeyEmpty.hidden = false;
}

function forceSignOut(message, ok = false) {
  stopCountdown();
  session = null;
  mfaChallenge = null;
  persistSession();
  setSessionChip(null);
  resetDashboard();
  show("signin");
  if (message) showMsg($("signin-msg"), message, ok);
}

// ── Two-factor (TOTP) card ───────────────────────────────────────────────────

async function loadTwoFactorStatus() {
  try {
    renderTwoFactorStatus(await authedApi("/auth/2fa/status"));
  } catch (error) {
    showMsg($("tfa-card-msg"), translateServerMessage(error.message));
  }
}

function renderTwoFactorStatus(status) {
  const badge = $("tfa-status-badge");
  badge.textContent = status.isEnabled ? t("tfa.badge-enabled") : t("tfa.badge-off");
  badge.classList.toggle("is-on", status.isEnabled);
  $("tfa-recovery-left").textContent = status.isEnabled
    ? (status.remainingRecoveryCodes === 1
        ? t("tfa.recovery-left-one")
        : t("tfa.recovery-left-other", { count: status.remainingRecoveryCodes }))
    : "";
  $("tfa-enroll-start").hidden = status.isEnabled;
  $("form-tfa-disable").hidden = !status.isEnabled;
  $("profile-2fa").textContent = status.isEnabled ? t("common.enabled") : t("common.off");
  if (!status.isEnabled) {
    $("tfa-recovery-codes").hidden = true;
    hideEnrollmentPanel();
  }
}

function hideEnrollmentPanel() {
  $("tfa-enroll-confirm").hidden = true;
  $("tfa-qr").innerHTML = ""; // library-generated SVG only, never user input
  $("tfa-sharedkey").textContent = "";
  $("tfa-confirm-code").value = "";
}

$("btn-tfa-enroll").addEventListener("click", async () => {
  const msg = $("tfa-card-msg");
  hideMsg(msg);
  await withBusy($("btn-tfa-enroll"), async () => {
    try {
      const enrollment = await authedApi("/auth/2fa/enroll", { method: "POST" });
      const qr = window.qrcode(0, "M");
      qr.addData(enrollment.authenticatorUri);
      qr.make();
      $("tfa-qr").innerHTML = qr.createSvgTag({ cellSize: 4, margin: 2, scalable: true });
      $("tfa-sharedkey").textContent = enrollment.sharedKey;
      $("tfa-enroll-start").hidden = true;
      $("tfa-enroll-confirm").hidden = false;
      $("tfa-confirm-code").focus();
    } catch (error) {
      showMsg(msg, translateServerMessage(error.message));
    }
  });
});

$("btn-tfa-enroll-cancel").addEventListener("click", () => {
  hideEnrollmentPanel();
  $("tfa-enroll-start").hidden = false;
  $("btn-tfa-enroll").focus();
});

$("form-tfa-confirm").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("tfa-card-msg");
  hideMsg(msg);
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      const response = await authedApi("/auth/2fa/enroll/confirm", {
        method: "POST",
        body: { code: $("tfa-confirm-code").value.trim() },
      });
      hideEnrollmentPanel();
      const list = $("tfa-recovery-list");
      list.replaceChildren(...response.recoveryCodes.map((code) => {
        const item = document.createElement("li");
        item.textContent = code;
        return item;
      }));
      renderTwoFactorStatus({ isEnabled: true, remainingRecoveryCodes: response.recoveryCodes.length });
      $("tfa-recovery-codes").hidden = false;
      // The confirm form vanished and one-time codes appeared: put focus (and
      // the screen-reader reading cursor) on the "save these codes" message.
      focusEl($("tfa-recovery-heading"));
    } catch (error) {
      showMsg(msg, translateServerMessage(error.message));
    }
  });
});

$("form-tfa-disable").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("tfa-card-msg");
  hideMsg(msg);
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      const response = await authedApi("/auth/2fa/disable", {
        method: "POST",
        body: { code: $("tfa-disable-code").value.trim() },
      });
      $("tfa-disable-code").value = "";
      renderTwoFactorStatus({ isEnabled: false, remainingRecoveryCodes: 0 });
      showMsg(msg, translateServerMessage(response.message), true);
    } catch (error) {
      showMsg(msg, translateServerMessage(error.message));
    }
  });
});

// ── Passkeys card ────────────────────────────────────────────────────────────

async function loadPasskeys() {
  if (!webauthnSupported()) {
    showMsg($("passkey-msg"), t("passkey.webauthn-unsupported-register"));
    return;
  }
  try {
    const response = await authedApi("/auth/passkeys");
    renderPasskeys(response.passkeys);
  } catch (error) {
    showMsg($("passkey-msg"), translateServerMessage(error.message));
  }
}

function renderPasskeys(passkeys) {
  const list = $("passkey-list");
  const empty = $("passkey-empty");
  // Keep the data-i18n key in sync so a language switch re-renders this text.
  empty.dataset.i18n = "passkey.empty";
  empty.textContent = t("passkey.empty");
  empty.hidden = passkeys.length > 0;
  list.replaceChildren(...passkeys.map((passkey) => {
    const item = document.createElement("li");

    const main = document.createElement("span");
    main.className = "item-main";
    const displayName = passkey.name || t("passkey.unnamed");
    main.textContent = displayName;
    const sub = document.createElement("span");
    sub.className = "item-sub";
    // " · "-joined metadata fragments (not a composed sentence).
    sub.textContent =
      t("passkey.added", { date: formatDate(passkey.createdAt) })
      + (passkey.isBackedUp ? ` · ${t("passkey.synced")}` : "");
    main.append(sub);

    const remove = document.createElement("button");
    remove.type = "button";
    remove.className = "btn btn-danger btn-small";
    remove.textContent = t("common.remove");
    remove.setAttribute("aria-label", t("passkey.remove-aria", { name: displayName }));
    remove.addEventListener("click", async () => {
      // Two-step confirm: deleting a passkey removes a way to sign in, so a
      // single mis-click shouldn't be enough. The armed state reverts after 4 s.
      if (remove.dataset.confirm !== "armed") {
        remove.dataset.confirm = "armed";
        remove.textContent = t("passkey.confirm-remove");
        remove.classList.add("is-armed");
        setTimeout(() => {
          if (!remove.isConnected) return;
          remove.dataset.confirm = "";
          remove.textContent = t("common.remove");
          remove.classList.remove("is-armed");
        }, 4000);
        return;
      }
      hideMsg($("passkey-msg"));
      await withBusy(remove, async () => {
        try {
          await authedApi(`/auth/passkeys/${encodeURIComponent(passkey.credentialId)}`, { method: "DELETE" });
          await loadPasskeys();
          showMsg($("passkey-msg"), t("passkey.removed", { name: displayName }), true);
          // The clicked button was destroyed with the list row — reanchor focus.
          focusEl($("passkey-msg"));
        } catch (error) {
          showMsg($("passkey-msg"), translateServerMessage(error.message));
        }
      });
    });

    item.append(main, remove);
    return item;
  }));
}

$("form-passkey-register").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("passkey-msg");
  hideMsg(msg);
  if (!webauthnSupported()) {
    showMsg(msg, t("passkey.webauthn-unsupported"));
    return;
  }
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      // begin (authenticated): creation options JSON; the challenge rides a same-origin cookie.
      const optionsJson = await authedApi("/auth/passkeys/register/begin", { method: "POST" });
      const credential = await navigator.credentials.create({ publicKey: parseCreationOptions(optionsJson) });
      const name = $("passkey-name").value.trim() || null;
      const response = await authedApi("/auth/passkeys/register/complete", {
        method: "POST",
        body: { credentialJson: JSON.stringify(credentialToJSON(credential)), name },
      });
      $("passkey-name").value = "";
      await loadPasskeys();
      // Two complete sentences joined with a space — each stays a whole unit.
      showMsg(msg, `${translateServerMessage(response.message)} ${t("passkey.registered-next")}`, true);
    } catch (error) {
      if (error.name === "NotAllowedError") {
        showMsg(msg, t("passkey.prompt-cancelled"));
      } else if (error.name === "InvalidStateError") {
        showMsg(msg, t("passkey.already-registered"));
      } else {
        showMsg(msg, translateServerMessage(error.message));
      }
    }
  });
});

// ── Secure notes card ────────────────────────────────────────────────────────

// Page size kept small on purpose: it makes the backend's keyset pagination
// (items + nextCursor) actually visible in the demo via the Load-more button.
const NOTES_PAGE_SIZE = 20;

async function loadNotes() {
  try {
    const page = await authedApi(`/notes?limit=${NOTES_PAGE_SIZE}`);
    notesCursor = page.nextCursor;
    renderNotes(page.items);
    $("btn-notes-more").hidden = !notesCursor;
  } catch (error) {
    $("note-empty").hidden = true;
    showMsg($("note-msg"), translateServerMessage(error.message));
  }
}

function noteListItem(note) {
  const item = document.createElement("li");

  const open = document.createElement("button");
  open.type = "button";
  open.className = "linklike item-main";
  open.textContent = note.title;
  open.addEventListener("click", () => {
    hideMsg($("note-msg"));
    openNote(note.id);
  });

  const sub = document.createElement("span");
  sub.className = "item-sub";
  const tags = note.tags?.length ? ` · ${note.tags.join(", ")}` : "";
  sub.textContent = `${categoryLabel(note.category)} · ${formatDate(note.createdAt)}${tags}`;

  const main = document.createElement("span");
  main.className = "item-main";
  main.append(open, sub);
  item.append(main);
  return item;
}

function renderNotes(notes) {
  const list = $("note-list");
  const empty = $("note-empty");
  // Keep the data-i18n key in sync so a language switch re-renders this text.
  empty.dataset.i18n = "notes.empty";
  empty.textContent = t("notes.empty");
  empty.hidden = notes.length > 0;
  list.replaceChildren(...notes.map(noteListItem));
}

$("btn-notes-more").addEventListener("click", async () => {
  hideMsg($("note-msg"));
  await withBusy($("btn-notes-more"), async () => {
    try {
      const page = await authedApi(`/notes?limit=${NOTES_PAGE_SIZE}&cursor=${encodeURIComponent(notesCursor)}`);
      notesCursor = page.nextCursor;
      $("note-list").append(...page.items.map(noteListItem));
      $("btn-notes-more").hidden = !notesCursor;
    } catch (error) {
      showMsg($("note-msg"), translateServerMessage(error.message));
    }
  });
});

async function openNote(id) {
  try {
    const note = await authedApi(`/notes/${id}`);
    $("note-detail-title").textContent = note.title;
    // " · "-joined metadata fragments (not a composed sentence).
    $("note-detail-meta").textContent =
      `${categoryLabel(note.category)} · ${t("notes.created", { date: formatDate(note.createdAt) })}` +
      `${note.tags?.length ? ` · ${note.tags.join(", ")}` : ""}`;
    $("note-detail-content").textContent = note.content; // decrypted server-side for the verified owner
    $("note-detail").hidden = false;
    // The panel sits below a possibly long list: bring it into view and move
    // focus there so the decrypted content is actually noticed.
    focusEl($("note-detail-title"));
    const reduceMotion = matchMedia("(prefers-reduced-motion: reduce)").matches;
    $("note-detail").scrollIntoView({ block: "nearest", behavior: reduceMotion ? "auto" : "smooth" });
  } catch (error) {
    showMsg($("note-msg"), translateServerMessage(error.message));
  }
}

$("form-note-create").addEventListener("submit", async (event) => {
  event.preventDefault();
  const msg = $("note-msg");
  hideMsg(msg);
  clearFieldErrors("form-note-create");
  await withBusy(submitButtonOf(event.target), async () => {
    try {
      const tags = $("note-tags").value.split(",").map((tag) => tag.trim()).filter(Boolean);
      const created = await authedApi("/notes", {
        method: "POST",
        body: {
          title: $("note-title").value.trim(),
          content: $("note-content").value,
          category: $("note-category").value,
          tags,
        },
      });
      $("note-title").value = "";
      $("note-content").value = "";
      $("note-tags").value = "";
      // Refresh the list and open the new note first (they are independent),
      // THEN show the success message — the old order let openNote's cleanup
      // hide the message after a few hundred milliseconds.
      await Promise.all([loadNotes(), openNote(created.id)]);
      showMsg(msg, t("notes.created-msg"), true);
    } catch (error) {
      showFormError("form-note-create", error, msg);
    }
  });
});

// ── Boot ─────────────────────────────────────────────────────────────────────

function init() {
  loadSession();
  // Localize the static chrome before any view becomes visible (the English
  // defaults baked into index.html covered the first paint).
  applyTranslations();

  if (!webauthnSupported()) {
    $("btn-passkey-login").disabled = true;
    const hint = $("passkey-login-hint");
    // Swap the data-i18n key too, so a language switch keeps this state.
    hint.dataset.i18n = "passkey.webauthn-unsupported-hint";
    hint.textContent = t("passkey.webauthn-unsupported-hint");
  }

  const path = location.pathname.replace(/\/+$/, "") || "/";
  if (path === "/confirm-email") {
    handleConfirmEmailLanding();
  } else if (path === "/reset-password") {
    handleResetPasswordLanding();
  } else if (session?.refreshToken) {
    // Page (re)load: don't steal focus from the top of the document.
    enterDashboard({ focusHeading: false });
  } else {
    show("signin", { focusHeading: false });
  }
}

init();
