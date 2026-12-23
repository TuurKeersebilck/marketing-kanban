import { describe, expect, it } from "vitest";
import backendProps from "../../../../backend/Directory.Build.props?raw";
import packageJson from "../../../package.json";
import { APP_COMMIT, APP_VERSION, versionLabel } from "@/lib/version";

/** #167: the version the app shows comes from package.json, the one releases bump. */
describe("version", () => {
  it("is package.json's, with the commit only when the build had one", () => {
    const { version } = packageJson;
    expect(APP_VERSION).toBe(version);
    expect(versionLabel).toBe(APP_COMMIT ? `${version} · ${APP_COMMIT}` : version);
  });

  it("is the backend's too: feedback reports say which version they are about (#198)", () => {
    expect(/<Version>(.*)<\/Version>/.exec(backendProps)?.[1]).toBe(packageJson.version);
  });
});
