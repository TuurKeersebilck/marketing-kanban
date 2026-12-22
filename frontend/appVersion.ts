import { readFileSync } from "node:fs";

/**
 * The running version (#167) for vite.config.ts and vitest.config.ts: frontend/package.json's, which
 * backend and frontend are released with, plus the commit when the build gets one (APP_COMMIT, set by
 * the image build in CI), because a rebuild of main without a version bump keeps the version number.
 */
export function appVersionDefines() {
  const { version } = JSON.parse(readFileSync(new URL("./package.json", import.meta.url), "utf8")) as { version: string };
  const commit = (process.env.APP_COMMIT ?? "").trim().slice(0, 7);
  return {
    __APP_VERSION__: JSON.stringify(version),
    __APP_COMMIT__: JSON.stringify(/^[0-9a-f]{7}$/.test(commit) ? commit : ""),
  };
}
