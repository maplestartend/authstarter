// ─────────────────────────────────────────────────────────────────────────────
// Tiny same-origin API client for the AuthStarter demo UI.
//
// - Same-origin fetch keeps default `credentials: "same-origin"`, so the
//   Data-Protection cookie that carries the WebAuthn challenge flows
//   automatically (the reason this UI is served by the API itself).
// - Errors are RFC 9457 problem+json → normalized into ApiError with a
//   human-readable message (validation errors flattened).
// ─────────────────────────────────────────────────────────────────────────────

// i18n.js imports nothing from api.js/app.js, so this import stays acyclic.
import { t } from "./i18n.js";

const BASE = "/api/v1";

export class ApiError extends Error {
  constructor(status, problem) {
    super(ApiError.messageFrom(status, problem));
    this.name = "ApiError";
    this.status = status;
    this.problem = problem;
  }

  static messageFrom(status, problem) {
    // Client-generated messages are localized here; server problem-details
    // sentences stay English and are mapped at display time by
    // translateServerMessage() in i18n.js.
    if (status === 429) {
      return t("api.rate-limited");
    }
    if (problem && typeof problem === "object") {
      // ValidationProblemDetails: { errors: { Field: ["msg", …] } }
      if (problem.errors && typeof problem.errors === "object") {
        const parts = Object.values(problem.errors).flat();
        if (parts.length > 0) return parts.join(" ");
      }
      if (problem.detail) return problem.detail;
      if (problem.title) return problem.title;
    }
    return t("api.request-failed", { status });
  }
}

/**
 * Perform an API request. Returns the parsed JSON body (or null for 204).
 * @param {string} path        Path under /api/v1, e.g. "/auth/login".
 * @param {object} [options]
 * @param {string} [options.method]  HTTP method (default GET).
 * @param {object} [options.body]    JSON-serializable request body.
 * @param {string} [options.token]   Bearer access token, if the endpoint needs auth.
 */
export async function api(path, { method = "GET", body, token } = {}) {
  const headers = {};
  if (body !== undefined) headers["Content-Type"] = "application/json";
  if (token) headers["Authorization"] = `Bearer ${token}`;

  let response;
  try {
    response = await fetch(BASE + path, {
      method,
      headers,
      body: body !== undefined ? JSON.stringify(body) : undefined,
      // Generous cap: a free-tier cold start can take ~50 s, but a request must
      // never hang forever (withBusy would leave the button disabled for good).
      signal: AbortSignal.timeout(90_000),
    });
  } catch (error) {
    if (error.name === "TimeoutError" || error.name === "AbortError") {
      throw new ApiError(0, { detail: t("api.timeout") });
    }
    // fetch rejects with a TypeError on network-layer failure (offline, DNS,
    // server unreachable) — wrap it so the message is localized, not the
    // browser's raw English "Failed to fetch".
    if (error instanceof TypeError) {
      throw new ApiError(0, { detail: t("api.network-error") });
    }
    throw error;
  }

  if (response.status === 204) return null;

  let payload = null;
  const text = await response.text();
  if (text) {
    try {
      payload = JSON.parse(text);
    } catch {
      payload = null; // non-JSON body (e.g. bare 429) — fall through to status-based message
    }
  }

  if (!response.ok) throw new ApiError(response.status, payload);
  return payload;
}
