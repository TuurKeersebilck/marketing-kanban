import { fileURLToPath, URL } from "node:url";
import { defineConfig } from "vite";
import vue from "@vitejs/plugin-vue";
import tailwindcss from "@tailwindcss/vite";

// The SPA and API share one origin: in dev Vite proxies /api to the backend, in production the
// frontend nginx does. So there is no CORS configuration anywhere (see vault MarketingKanban/security).
export default defineConfig({
  plugins: [vue(), tailwindcss()],
  resolve: {
    alias: {
      "@": fileURLToPath(new URL("./src", import.meta.url)),
    },
  },
  server: {
    proxy: {
      "/api": {
        target: process.env.API_PROXY_TARGET ?? "http://localhost:5080",
        changeOrigin: true,
        ws: true, // SignalR (Phase 4)
      },
    },
  },
});
