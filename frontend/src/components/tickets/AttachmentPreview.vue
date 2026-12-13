<script setup lang="ts">
import { computed, onBeforeUnmount, ref, shallowRef, watch, type Component } from "vue";
import { ChevronLeft, ChevronRight, Download, Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { attachmentService, formatSize, type Attachment } from "@/services/attachments";
import { TEXT_PREVIEW_MAX_BYTES, mediaType, previewKind } from "@/lib/attachmentPreview";

/**
 * Shows an attachment inside the app (#135): images, PDFs (pdf.js), text and video or audio. The bytes
 * come from the same authorized download endpoint. Text is shown as text, media plays from a blob with a
 * type from a fixed list, a PDF is drawn on canvases: no file is ever opened as a page of our origin.
 */
const props = defineProps<{ boardId: string; files: Attachment[] }>();
const current = defineModel<Attachment | null>("file", { required: true });

const open = computed({
  get: () => current.value !== null,
  set: (value) => {
    if (!value) current.value = null;
  },
});
const index = computed(() => props.files.findIndex((f) => f.id === current.value?.id));
const kind = computed(() => (current.value ? previewKind(current.value) : null));

const state = ref<"loading" | "ready" | "failed">("loading");
const text = ref("");
const cut = ref(false);
const mediaUrl = ref<string | null>(null);
const pdfData = shallowRef<ArrayBuffer | null>(null);
const pdfView = shallowRef<Component | null>(null);
let controller: AbortController | null = null;

function reset() {
  controller?.abort();
  controller = null;
  if (mediaUrl.value) URL.revokeObjectURL(mediaUrl.value);
  mediaUrl.value = null;
  text.value = "";
  cut.value = false;
  pdfData.value = null;
}

async function show(file: Attachment) {
  reset();
  state.value = "loading";
  const k = previewKind(file);
  if (k === "image") return; // the <img> reports its own load or error
  if (!k) {
    state.value = "failed"; // no longer a type we show (changed meanwhile): offer the download
    return;
  }
  const own = (controller = new AbortController());
  try {
    if (k === "text") {
      // As bytes, then only the start decoded: a 25 MB log never becomes one huge string.
      const blob = await attachmentService.content(props.boardId, file.id, "blob", own.signal);
      if (own.signal.aborted) return;
      cut.value = blob.size > TEXT_PREVIEW_MAX_BYTES;
      text.value = await (cut.value ? blob.slice(0, TEXT_PREVIEW_MAX_BYTES) : blob).text();
      if (own.signal.aborted) return;
      state.value = "ready";
    } else if (k === "pdf") {
      const [data, view] = await Promise.all([
        attachmentService.content(props.boardId, file.id, "arraybuffer", own.signal),
        pdfView.value ?? import("./PdfPages.vue").then((m) => m.default),
      ]);
      if (own.signal.aborted) return;
      pdfView.value = view;
      pdfData.value = data;
      // "ready" comes from the pages once pdf.js has read the file.
    } else {
      const blob = await attachmentService.content(props.boardId, file.id, "blob", own.signal);
      if (own.signal.aborted) return;
      mediaUrl.value = URL.createObjectURL(new Blob([blob], { type: mediaType(file, k) }));
      state.value = "ready";
    }
  } catch {
    if (!own.signal.aborted) state.value = "failed";
  }
}

watch(current, (file) => (file ? void show(file) : reset()), { immediate: true });
onBeforeUnmount(reset);

function go(step: number) {
  const next = props.files[index.value + step];
  if (next) current.value = next;
}

/** Arrow keys page through the files, except where they already mean something (a player, the text). */
function onKey(e: KeyboardEvent) {
  if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
  const target = e.target as HTMLElement | null;
  if (target?.closest("video, audio, pre, input, textarea")) return;
  e.preventDefault();
  go(e.key === "ArrowLeft" ? -1 : 1);
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogContent
      class="flex h-[90dvh] flex-col gap-3 p-4 sm:max-w-5xl max-sm:h-dvh max-sm:max-w-full max-sm:rounded-none"
      data-testid="attachment-preview"
      @keydown="onKey"
    >
      <DialogHeader class="min-w-0 pr-8 text-left">
        <DialogTitle class="truncate" data-testid="attachment-preview-title">{{ current?.fileName }}</DialogTitle>
        <DialogDescription class="flex flex-wrap items-center gap-x-2 text-xs">
          <span v-if="current">{{ formatSize(current.size) }}</span>
          <span v-if="files.length > 1">· {{ index + 1 }} of {{ files.length }}</span>
        </DialogDescription>
      </DialogHeader>

      <div data-preview-scroll class="relative min-h-0 flex-1 overflow-auto rounded-md bg-muted/40" data-testid="attachment-preview-body">
        <div v-if="state === 'loading'" class="absolute inset-0 flex items-center justify-center" data-testid="attachment-preview-loading">
          <Loader2 class="size-6 animate-spin text-muted-foreground" aria-hidden="true" />
          <span class="sr-only">Loading preview</span>
        </div>

        <div v-if="state === 'failed'" class="flex h-full flex-col items-center justify-center gap-3 p-6 text-center" data-testid="attachment-preview-failed">
          <p class="text-sm text-muted-foreground">This file can't be shown here. Download it to open it.</p>
          <Button v-if="current" as="a" :href="current.url" :download="current.fileName" variant="outline" size="sm">
            <Download class="size-4" /> Download
          </Button>
        </div>

        <template v-else-if="current">
          <div v-if="kind === 'image'" class="flex h-full items-center justify-center p-2">
            <img
              :key="current.id"
              :src="current.url"
              :alt="current.fileName"
              class="max-h-full max-w-full object-contain"
              data-testid="attachment-preview-image"
              @load="state = 'ready'"
              @error="state = 'failed'"
            />
          </div>
          <pre
            v-else-if="kind === 'text' && state === 'ready'"
            class="min-h-full p-4 font-mono text-xs leading-relaxed break-words whitespace-pre-wrap"
            tabindex="0"
            data-testid="attachment-preview-text"
          >{{ text }}<template v-if="cut">

[Only the start is shown here. Download the file for the rest.]</template></pre>
          <div v-else-if="kind === 'pdf' && pdfData && pdfView" class="p-2 sm:p-4">
            <component :is="pdfView" :key="current.id" :data="pdfData" @loaded="state = 'ready'" @failed="state = 'failed'" />
          </div>
          <div v-else-if="kind === 'video' && mediaUrl" class="flex h-full items-center justify-center bg-black">
            <video :src="mediaUrl" controls class="max-h-full max-w-full" data-testid="attachment-preview-video" @error="state = 'failed'" />
          </div>
          <div v-else-if="kind === 'audio' && mediaUrl" class="flex h-full items-center justify-center p-6">
            <audio :src="mediaUrl" controls class="w-full max-w-md" data-testid="attachment-preview-audio" @error="state = 'failed'" />
          </div>
        </template>
      </div>

      <div class="flex items-center gap-2">
        <Button variant="outline" size="icon" :disabled="index <= 0" aria-label="Previous file" data-testid="attachment-preview-prev" @click="go(-1)">
          <ChevronLeft class="size-4" />
        </Button>
        <Button variant="outline" size="icon" :disabled="index < 0 || index >= files.length - 1" aria-label="Next file" data-testid="attachment-preview-next" @click="go(1)">
          <ChevronRight class="size-4" />
        </Button>
        <Button v-if="current" as="a" :href="current.url" :download="current.fileName" variant="outline" size="sm" class="ml-auto">
          <Download class="size-4" /> Download
        </Button>
      </div>
    </DialogContent>
  </Dialog>
</template>
