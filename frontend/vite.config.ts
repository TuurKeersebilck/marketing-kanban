import { readdirSync, readFileSync } from "node:fs";
import { fileURLToPath, URL } from "node:url";
import { defineConfig, type Plugin } from "vite";
import vue from "@vitejs/plugin-vue";
import tailwindcss from "@tailwindcss/vite";
import { appVersionDefines } from "./appVersion";
import { licences } from "./licences";

/**
 * pdf.js (#135) reads these at runtime from our own origin (the CSP allows nothing else): character maps for
 * CJK text, the standard fonts a PDF may name without embedding, and the plain-JS image decoders (JPEG 2000,
 * JBIG2) it uses with WebAssembly off, each with its licence. Not its Liberation Sans, which is GPL (#245): a PDF
 * that names Arial or Helvetica gets the reader's own, or their sans-serif font. Served under /pdfjs/, fetched only by a
 * PDF that needs them.
 */
function pdfjsData(): Plugin {
  const root = fileURLToPath(new URL("./node_modules/pdfjs-dist/", import.meta.url));
  const keep: Record<string, (name: string) => boolean> = {
    cmaps: () => true,
    standard_fonts: (name) => !/liberation/i.test(name),
    wasm: (name) => /_nowasm_fallback\.js$|^LICENSE_(PDFJS_)?(JBIG2|OPENJPEG)$/.test(name),
  };
  const files = () => Object.entries(keep).flatMap(([dir, ok]) => readdirSync(root + dir).filter(ok).map((n) => `${dir}/${n}`));
  return {
    name: "pdfjs-data",
    generateBundle() {
      for (const file of files())
        this.emitFile({ type: "asset", fileName: `pdfjs/${file}`, originalFileName: root + file, source: readFileSync(root + file) });
    },
    configureServer(server) {
      server.middlewares.use("/pdfjs/", (req, res, next) => {
        let file = "";
        try {
          file = decodeURIComponent((req.url ?? "").split("?")[0]!).replace(/^\//, "");
        } catch {
          return next(); // a malformed address is simply not one of ours
        }
        if (!files().includes(file)) return next(); // only the listed files: no path from the request reaches the disk
        res.setHeader("Content-Type", file.endsWith(".js") ? "text/javascript" : "application/octet-stream");
        res.end(readFileSync(root + file));
      });
    },
  };
}

// The SPA and API share one origin: in dev Vite proxies /api to the backend, in production the
// frontend nginx does. So there is no CORS configuration anywhere (see vault MarketingKanban/security).
export default defineConfig({
  plugins: [vue(), tailwindcss(), pdfjsData(), licences()],
  define: appVersionDefines(),
  resolve: {
    alias: {
      "@": fileURLToPath(new URL("./src", import.meta.url)),
    },
  },
  build: {
    // Small files go into the CSS as data: addresses, which the CSP (font-src 'self') refuses for fonts.
    assetsInlineLimit: (file) => (/\.woff2?$/.test(file) ? false : undefined),
    rolldownOptions: {
      output: {
        // nginx's mime.types has no .mjs, and with nosniff a module worker served as
        // application/octet-stream is refused: the pdf.js worker (#135) must end in .js.
        assetFileNames: (asset) =>
          asset.names.some((n) => n.endsWith(".mjs")) ? "assets/[name]-[hash].js" : "assets/[name]-[hash][extname]",
      },
    },
  },
  server: {
    proxy: {
      // Where AI assistants look up how to sign in (#156).
      "/.well-known/oauth-": { target: process.env.API_PROXY_TARGET ?? "http://localhost:5080", changeOrigin: true },
      "/api": {
        target: process.env.API_PROXY_TARGET ?? "http://localhost:5080",
        changeOrigin: true,
        ws: true, // SignalR (Phase 4)
      },
    },
  },
});
