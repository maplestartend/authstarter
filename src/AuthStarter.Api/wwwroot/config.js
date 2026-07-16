// ─────────────────────────────────────────────────────────────────────────────
// AuthStarter demo UI — deploy-time settings (plain JS on purpose: no build
// step; edit in place / patch at deploy time).
//
// demoEmail / demoPassword drive the "Use the demo account" button on the
// sign-in view. Fill them ONLY with the throwaway demo account you seed via
// Demo__SeedUser__* (those credentials are public by design — they also go in
// the README). NEVER put a real user's credentials here: this file is served
// to every visitor and is committed to git.
//
// Leave both empty to hide the button entirely.
// ─────────────────────────────────────────────────────────────────────────────
window.AUTHSTARTER_DEMO_CONFIG = {
  demoEmail: "demo@authstarter.dev",
  demoPassword: "Demo-AuthStarter-2026!",
};
