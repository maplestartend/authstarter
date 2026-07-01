# Cryptography

> 🌐 **English** · [繁體中文](./cryptography.zh-TW.md)

> Encoding vs encryption vs hashing — and how each is implemented and tested here.
> ← back to the [README](../README.md).

## The distinction that matters

| | Reversible? | Needs a key? | Right tool for | Wrong if used for |
|---|---|---|---|---|
| **Encoding** (Base64/Base64Url) | yes | no | transport formatting | "hiding" data — it's not security at all |
| **Encryption** (AES‑256‑GCM) | yes, **with the key** | yes | data you must read back (PII) | passwords (you never need to read them back) |
| **Hashing / KDF** (Argon2id) | **no** | salt (+ optional pepper) | passwords, integrity | data you must recover |

All three appear in AuthStarter: opaque tokens are base64url‑**encoded**, PII is AES‑GCM‑**encrypted**, passwords are
Argon2id‑**hashed**. Using the wrong one is the classic failure (e.g. "encrypting" a password so it can be
decrypted, or base64‑encoding a secret and calling it protected).

## Passwords — Argon2id

Implemented in `Argon2PasswordHasher` (a custom `IPasswordHasher<AppUser>` backed by Konscious), with the PHC
encoded hash parsed/produced by `Argon2EncodedHash`.

- **Parameters** (`Crypto:PasswordHashing`, OWASP‑aligned): `MemorySizeKib = 65536` (**64 MiB**), `Iterations = 3`,
  `DegreeOfParallelism = 1`, `SaltSizeBytes = 16`, `HashSizeBytes = 32`. Salt is fresh CSPRNG per hash.
- **Self‑describing storage.** The stored value is the full PHC string
  `$argon2id$v=19$m=65536,t=3,p=1$<salt>$<hash>`, so the cost parameters travel **with** the hash. Verification
  recomputes at the hash's *original* cost — old hashes still verify after you raise the cost.
- **Transparent rehash.** `NeedsRehash` returns true when a stored hash is weaker than the current target on any of
  memory / iterations / parallelism / salt length / hash length. ASP.NET Identity then re‑hashes on the next
  successful login, so the fleet upgrades itself as users log in.
- **Constant‑time comparison.** The recomputed hash is compared with `CryptographicOperations.FixedTimeEquals`.
- **Defense in depth.** A degenerate/malformed stored hash is rejected by range checks in `TryParse` (rejecting
  `m=0`, `p=0`, empty hash, overflow‑inducing costs) and any Argon2 exception is caught and mapped to `Failed` —
  a bad hash never escapes as an HTTP 500.
- **Optional pepper.** `Crypto:PasswordPepper` (base64, ≥ 16 bytes) is mixed in as Argon2's `KnownSecret` — an
  app‑wide secret kept **outside** the database (env/KMS). With a pepper, a stolen DB alone can't be brute‑forced
  because the attacker is missing the secret.

> Never hash passwords with bare SHA/MD5 — they're fast, which is exactly wrong for password storage. Argon2id is
> memory‑hard, so GPU/ASIC attackers gain far less.

## PII at rest — AES‑256‑GCM

Implemented in `AesGcmFieldEncryptor` (BCL `System.Security.Cryptography.AesGcm`), with the on‑disk format handled by
`FieldCipherCodec` and exposed to the domain as the opaque `EncryptedField` value object. Encrypted columns today:
`SecureNote.Content`, and `AppUser.FullName` / `AppUser.DateOfBirth`.

- **AEAD** — GCM provides confidentiality **and** integrity in one pass. A tampered ciphertext fails the
  authentication tag check and throws `AuthenticationTagMismatchException`, which is **never caught** (no
  null/empty fallback — a failure is a failure).
- **Nonce** — a fresh **96‑bit CSPRNG** nonce per encryption (`RandomNumberGenerator.GetBytes(12)`), never a
  counter. **Tag** — 128‑bit.
- **AAD = the column name.** The associated data is the field name (e.g. `"secure_note.content"`). This binds the
  ciphertext to its logical column: copying a ciphertext into a different field makes the tag check fail on decrypt.
- **Self‑describing payload** (`bytea`):

  ```
  [ version(1) | kidLen(1) | keyId(kidLen) | nonce(12) | ciphertext(..) | tag(16) ]
  ```

  Minimum length 31 bytes; an unknown version, a zero‑length kid, or a length that can't hold the header + nonce +
  tag throws `CryptographicException("Malformed encrypted field payload.")`. The embedded `keyId` lets a
  rotated‑out key still be selected for decryption.

> The `EncryptedField` value object and the XML doc on the encryptor describe the layout informally as
> `[keyId | nonce | ciphertext | tag]`; the *actual* serialized layout adds the leading `version` and `kidLen`
> bytes shown above (handled by `FieldCipherCodec`). The byte‑exact format is the 6‑field one.

### Nonce discipline (why this matters)

For AES‑GCM, **reusing a nonce under the same key is catastrophic** — it leaks the GHASH authentication key and can
expose plaintext. So nonces are *always* fresh CSPRNG output, never a resettable counter. With random 96‑bit
nonces the birthday bound means you should **rotate the active DEK well before ~2³² encryptions** under one key.
Rotation here is cheap (next section), so staying under budget is an operational checklist item, not a redesign.

## Searchable ciphertext — blind index

GCM ciphertext is opaque and non‑deterministic, so you can't index it or do equality lookups on it. For the columns
that must be searched (e.g. admin "find user by full name"), AuthStarter adds a **blind index** column:

- `HmacBlindIndex` computes **HMAC‑SHA256** over the normalized value (`value.Trim().ToUpperInvariant()`), producing
  a deterministic 32‑byte tag stored alongside the encrypted column.
- The HMAC key (`Crypto:BlindIndexKey`) is **independent** of the encryption DEKs and the pepper — compromising one
  doesn't weaken the others.
- Normalization makes the match case‑ and whitespace‑insensitive; because store and search use the same key and
  normalization, an exact‑match query is a simple `bytea =` on the index column.

Trade‑off (documented): a blind index reveals *equality* (two rows with the same name share the same index value).
That's an accepted, intentional property for an exact‑lookup column — it does not reveal the plaintext.

## Key management — envelope encryption

`EnvelopeKeyProvider` holds a ring of **Data Encryption Keys (DEKs)** keyed by `kid`:

- New data is encrypted under `Crypto:ActiveKeyId` (`CurrentKey`). Each DEK is a raw 32‑byte AES‑256 key supplied as
  a base64 secret (validated to be exactly 32 bytes at startup).
- Decryption picks the key by the **`kid` embedded in the ciphertext** (`GetKey(kid)`), so data written under an old
  key still decrypts after rotation. An unknown `kid` throws `KeyNotFoundException`.
- **Rotation is cheap:** add a new key to `Crypto:Keys`, bump `Crypto:ActiveKeyId`, and keep the old ids around. No
  bulk re‑encryption is required; old ciphertext continues to decrypt under its own `kid`, and only new writes use
  the new DEK.

In production the **envelope** model means the DEKs themselves are wrapped by a **KEK that never leaves a
KMS/Key Vault** — rotating the KEK only re‑wraps the small DEKs, never the bulk data. (In this template the DEKs are
injected already‑unwrapped as secrets; the wrapping is the prod deployment detail.)

## Data Protection — used only for short‑lived state

ASP.NET Core **Data Protection** (its key ring rotates ~every 90 days) is used here **only** for transient state —
antiforgery, the passkey challenge cookie, Identity's short‑lived tokens — **never** for long‑term PII at rest. If
you encrypted PII with Data Protection, a key‑ring roll could leave old payloads undecryptable. Long‑lived secrets
belong in the envelope/KMS model above.

## Fail‑fast wiring

All crypto adapters are **Singletons** (stateless, thread‑safe — `AesGcm` is constructed per call inside a `using`).
A `CryptoStartupValidator` hosted service resolves every crypto singleton at startup, forcing each constructor's
config validation to run **before the first request**, so a misconfigured key aborts boot instead of throwing a 500
later. In Development the ephemeral‑key fallback lets boot succeed with a logged warning; in Production missing or
invalid keys stop startup.

## How it's tested

`Infrastructure.UnitTests/Crypto` exercises round‑trips, tamper detection (flipped bytes / wrong AAD / wrong key →
exception), nonce uniqueness, the PHC parse/range guards, rehash detection, and blind‑index determinism +
case/whitespace normalization. The `EncryptedField` value object's defensive copy and value equality are covered in
`Domain.UnitTests`. End‑to‑end, `SecureNotesEndToEndTests` and `UsersEndToEndTests` write PII through the API and
assert the database column holds **opaque `bytea`**, then read it back decrypted.

← back to the [README](../README.md) · see also [`authentication.md`](./authentication.md)
