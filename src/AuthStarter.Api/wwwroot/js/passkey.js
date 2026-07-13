// ─────────────────────────────────────────────────────────────────────────────
// WebAuthn helpers for the AuthStarter demo UI.
//
// The API speaks the WebAuthn *JSON* wire format (base64url strings, as
// produced by ASP.NET Core Identity's passkey support and consumed by
// PublicKeyCredential.toJSON()). Browsers expose native converters
// (parseCreationOptionsFromJSON / toJSON) on recent versions; the manual
// base64url ↔ ArrayBuffer fallbacks below keep older browsers working and
// document the exact shape expected by the fido2 endpoints.
// ─────────────────────────────────────────────────────────────────────────────

/** base64url string → ArrayBuffer. */
export function b64urlToBuf(value) {
  const b64 = value.replace(/-/g, "+").replace(/_/g, "/").padEnd(Math.ceil(value.length / 4) * 4, "=");
  const bin = atob(b64);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  return bytes.buffer;
}

/** ArrayBuffer / TypedArray → base64url string. */
export function bufToB64url(buffer) {
  const bytes = buffer instanceof Uint8Array ? buffer : new Uint8Array(buffer);
  let bin = "";
  for (const b of bytes) bin += String.fromCharCode(b);
  return btoa(bin).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

/** PublicKeyCredentialCreationOptions JSON → options for navigator.credentials.create(). */
export function parseCreationOptions(json) {
  if (typeof PublicKeyCredential !== "undefined" && PublicKeyCredential.parseCreationOptionsFromJSON) {
    return PublicKeyCredential.parseCreationOptionsFromJSON(json);
  }
  const options = { ...json };
  options.challenge = b64urlToBuf(json.challenge);
  options.user = { ...json.user, id: b64urlToBuf(json.user.id) };
  if (json.excludeCredentials) {
    options.excludeCredentials = json.excludeCredentials.map((c) => ({ ...c, id: b64urlToBuf(c.id) }));
  }
  return options;
}

/** PublicKeyCredentialRequestOptions JSON → options for navigator.credentials.get(). */
export function parseRequestOptions(json) {
  if (typeof PublicKeyCredential !== "undefined" && PublicKeyCredential.parseRequestOptionsFromJSON) {
    return PublicKeyCredential.parseRequestOptionsFromJSON(json);
  }
  const options = { ...json };
  options.challenge = b64urlToBuf(json.challenge);
  if (json.allowCredentials) {
    options.allowCredentials = json.allowCredentials.map((c) => ({ ...c, id: b64urlToBuf(c.id) }));
  }
  return options;
}

/**
 * PublicKeyCredential → WebAuthn JSON wire format (what the API's
 * `credentialJson` field expects, matching PublicKeyCredential.toJSON()).
 */
export function credentialToJSON(credential) {
  if (typeof credential.toJSON === "function") {
    return credential.toJSON();
  }
  const response = credential.response;
  const json = {
    id: credential.id,
    rawId: bufToB64url(credential.rawId),
    type: credential.type,
    authenticatorAttachment: credential.authenticatorAttachment ?? null,
    clientExtensionResults: credential.getClientExtensionResults(),
    response: {
      clientDataJSON: bufToB64url(response.clientDataJSON),
    },
  };
  if (response.attestationObject) {
    // Registration (attestation)
    json.response.attestationObject = bufToB64url(response.attestationObject);
    if (typeof response.getTransports === "function") {
      json.response.transports = response.getTransports();
    }
  } else {
    // Login (assertion)
    json.response.authenticatorData = bufToB64url(response.authenticatorData);
    json.response.signature = bufToB64url(response.signature);
    json.response.userHandle = response.userHandle ? bufToB64url(response.userHandle) : null;
  }
  return json;
}

/** True when the browser can do WebAuthn at all. */
export function webauthnSupported() {
  return typeof navigator !== "undefined" && !!navigator.credentials && typeof PublicKeyCredential !== "undefined";
}
