/** What the app shows as its version (#167): "0.9.0", or "0.9.0 · 57db927" for an image built in CI. */
export const APP_VERSION = __APP_VERSION__;
export const APP_COMMIT = __APP_COMMIT__;
export const versionLabel = APP_COMMIT ? `${APP_VERSION} · ${APP_COMMIT}` : APP_VERSION;
