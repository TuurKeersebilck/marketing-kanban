import { readFileSync } from "node:fs";
import { fileURLToPath, URL } from "node:url";
import { defineConfig } from "vitest/config";
import vue from "@vitejs/plugin-vue";
import { appVersionDefines } from "./appVersion";

/** For version.spec.ts. Read here: Vite refuses to import a file from outside frontend/, unless its cache still has it. */
const backendProps = readFileSync(new URL("../backend/Directory.Build.props", import.meta.url), "utf8");

// Standalone rather than merged with vite.config.ts: the Tailwind plugin does nothing for tests
// but costs startup time on every run (same choice as TimeManagement).
export default defineConfig({
  plugins: [vue()],
  define: appVersionDefines(),
  resolve: {
    alias: {
      "@": fileURLToPath(new URL("./src", import.meta.url)),
    },
  },
  test: {
    environment: "happy-dom",
    env: { BACKEND_VERSION: /<Version>(.*)<\/Version>/.exec(backendProps)?.[1] ?? "" },
    globals: true,
    setupFiles: ["./src/test/setup.ts"],
    include: ["src/**/*.spec.ts"],
    restoreMocks: true,
  },
});
