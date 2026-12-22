import { fileURLToPath, URL } from "node:url";
import { defineConfig } from "vitest/config";
import vue from "@vitejs/plugin-vue";
import { appVersionDefines } from "./appVersion";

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
    globals: true,
    setupFiles: ["./src/test/setup.ts"],
    include: ["src/**/*.spec.ts"],
    restoreMocks: true,
  },
});
