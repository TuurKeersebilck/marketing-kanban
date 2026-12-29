<script setup lang="ts">
import { nextTick, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { GlobalWorkerOptions, getDocument, type PDFDocumentLoadingTask, type PDFDocumentProxy, type RenderTask } from "pdfjs-dist";
import workerUrl from "pdfjs-dist/build/pdf.worker.min.mjs?url";
import { PDF_PREVIEW_MAX_PAGES } from "@/lib/attachmentPreview";

/**
 * A PDF drawn page by page onto canvases with pdf.js (#135), loaded only when a PDF is opened.
 * Canvases only: no PDF scripts, forms or links run, and nothing of the file reaches the page's DOM.
 * A page is drawn when it scrolls near and cleared when it scrolls far away, so a long document
 * doesn't hold every page in memory at once.
 */
const props = defineProps<{ data: ArrayBuffer }>();
const emit = defineEmits<{ failed: []; loaded: [pages: number] }>();

GlobalWorkerOptions.workerSrc = workerUrl;

const pages = ref<{ n: number; width: number; height: number }[]>([]);
const total = ref(0);
const canvases = new Map<number, HTMLCanvasElement>();
const drawn = new Set<number>();
const doc = shallowRef<PDFDocumentProxy | null>(null);
let task: PDFDocumentLoadingTask | null = null;
let observer: IntersectionObserver | null = null;
const container = ref<HTMLElement | null>(null);

/** Width the pages are laid out at; the canvas gets the device's pixel ratio on top (capped at 2). */
function layoutWidth() {
  return Math.max(200, (container.value?.clientWidth ?? 800) - 2);
}

/**
 * Each draw of a page gets a number; releasing the page moves the number on and cancels its render. A draw
 * that finds its number outdated after an await stops, so an old draw never paints a released canvas or
 * runs next to a newer one (pdf.js refuses two renders on one canvas).
 */
const generation = new Map<number, number>();
const rendering = new Map<number, RenderTask>();
const next = (n: number) => {
  const g = (generation.get(n) ?? 0) + 1;
  generation.set(n, g);
  return g;
};

async function draw(n: number) {
  const canvas = canvases.get(n);
  if (!doc.value || !canvas || drawn.has(n)) return;
  drawn.add(n);
  const g = next(n);
  const current = () => generation.get(n) === g;
  try {
    const page = await doc.value.getPage(n);
    if (!current()) return;
    const base = page.getViewport({ scale: 1 });
    const scale = layoutWidth() / base.width;
    const ratio = Math.min(window.devicePixelRatio || 1, 2);
    const viewport = page.getViewport({ scale: scale * ratio });
    canvas.width = Math.floor(viewport.width);
    canvas.height = Math.floor(viewport.height);
    const slot = pages.value[n - 1];
    if (slot) Object.assign(slot, { width: viewport.width, height: viewport.height }); // its own shape, not page 1's
    const task = page.render({ canvas, viewport });
    rendering.set(n, task);
    await task.promise;
  } catch {
    if (current()) drawn.delete(n); // one broken page: the rest still shows, and it can try again
  } finally {
    if (current()) rendering.delete(n);
  }
}

/** A page far out of view gives its pixels back (its placeholder keeps the size); it draws again on return. */
function release(n: number) {
  const canvas = canvases.get(n);
  if (!canvas || !drawn.has(n)) return;
  next(n);
  rendering.get(n)?.cancel();
  rendering.delete(n);
  drawn.delete(n);
  canvas.width = 0;
  canvas.height = 0;
}

onMounted(async () => {
  try {
    // A copy: pdf.js takes over (detaches) the buffer it is given.
    task = getDocument({
      data: new Uint8Array(props.data.slice(0)),
      enableXfa: false,
      // Our own copies (vite.config.ts): fonts a PDF names without embedding them (not Arial or Helvetica), CJK character maps.
      cMapUrl: "/pdfjs/cmaps/",
      standardFontDataUrl: "/pdfjs/standard_fonts/",
      // WebAssembly would need 'wasm-unsafe-eval' in the CSP: pdf.js decodes JPEG 2000 and JBIG2 in plain JS instead.
      useWasm: false,
      wasmUrl: "/pdfjs/wasm/",
    });
    doc.value = await task.promise;
    total.value = doc.value.numPages;
    const shown = Math.min(total.value, PDF_PREVIEW_MAX_PAGES);
    const first = await doc.value.getPage(1);
    const size = first.getViewport({ scale: layoutWidth() / first.getViewport({ scale: 1 }).width });
    // Placeholders at the first page's size, so scrolling and the observer work before pages are drawn.
    pages.value = Array.from({ length: shown }, (_, i) => ({ n: i + 1, width: size.width, height: size.height }));
    emit("loaded", total.value);
    await nextTick();
    observer = new IntersectionObserver(
      (entries) =>
        entries.forEach((e) => {
          const n = Number((e.target as HTMLElement).dataset.page);
          if (e.isIntersecting) void draw(n);
          else release(n);
        }),
      { root: container.value?.closest("[data-preview-scroll]") ?? null, rootMargin: "800px 0px" },
    );
    canvases.forEach((c) => observer!.observe(c));
  } catch {
    emit("failed");
  }
});

onBeforeUnmount(() => {
  observer?.disconnect();
  void task?.destroy();
});

function register(n: number, el: unknown) {
  if (el instanceof HTMLCanvasElement) canvases.set(n, el);
  else canvases.delete(n);
}
</script>

<template>
  <div ref="container" class="space-y-3" data-testid="pdf-pages">
    <canvas
      v-for="p in pages"
      :key="p.n"
      :ref="(el) => register(p.n, el)"
      :data-page="p.n"
      :aria-label="`Page ${p.n} of ${total}`"
      role="img"
      class="mx-auto block w-full rounded bg-white shadow-sm"
      :style="{ aspectRatio: `${p.width} / ${p.height}` }"
    />
    <p v-if="total > pages.length" class="text-center text-sm text-muted-foreground" data-testid="pdf-more">
      Showing the first {{ pages.length }} of {{ total }} pages. Download the file to see the rest.
    </p>
  </div>
</template>
