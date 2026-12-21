/**
 * What the app shows as its version (#167): "0.9.0", or "0.9.0 · 57db927" for an image built in CI. It is the
 * frontend image's: CI builds and tags both images from the same commit, and docker-compose.yml pulls them
 * with the same tag, so they only differ when someone pins one image by hand.
 */
export const APP_VERSION = __APP_VERSION__;
export const APP_COMMIT = __APP_COMMIT__;
export const versionLabel = APP_COMMIT ? `${APP_VERSION} · ${APP_COMMIT}` : APP_VERSION;
