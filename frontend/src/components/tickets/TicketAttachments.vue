<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Download, FileText, Loader2, Paperclip, Trash2, Upload } from "@lucide/vue";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import AttachmentPreview from "@/components/tickets/AttachmentPreview.vue";
import { RESTORABLE } from "@/lib/deletions";
import { previewKind } from "@/lib/attachmentPreview";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import {
  ATTACHMENT_MAX_BYTES,
  INLINE_IMAGE_TYPES,
  attachmentService,
  formatSize,
  type Attachment,
} from "@/services/attachments";

const props = defineProps<{
  boardId: string;
  ticketId: string;
  editable: boolean;
}>();
/** A file was added or removed: the ticket's activity and "updated" time changed. */
const emit = defineEmits<{ changed: [] }>();

const toast = useAppToast();
const files = ref<Attachment[]>([]);
const loaded = ref(false);

let request = 0;
async function load() {
  const current = ++request;
  try {
    const list = await attachmentService.list(props.boardId, props.ticketId);
    if (current === request) files.value = list;
  } catch (err) {
    if (current === request) toast.error(toApiError(err).message);
  } finally {
    if (current === request) loaded.value = true;
  }
}
watch(() => [props.boardId, props.ticketId], () => {
  loaded.value = false;
  files.value = [];
  void load();
}, { immediate: true });

/** Uploads in progress, shown under the list with their progress. */
const uploading = ref<{ key: number; name: string; progress: number }[]>([]);
let uploadKey = 0;

async function upload(list: FileList | File[]) {
  const ticketId = props.ticketId;
  const boardId = props.boardId;
  for (const file of Array.from(list)) {
    if (file.size > ATTACHMENT_MAX_BYTES) {
      toast.error(`${file.name} is larger than 25 MB.`);
      continue;
    }
    if (file.size === 0) {
      toast.error(`${file.name} is empty.`);
      continue;
    }
    const entry = { key: ++uploadKey, name: file.name, progress: 0 };
    uploading.value.push(entry);
    try {
      const created = await attachmentService.upload(boardId, ticketId, file, false, (p) => {
        const live = uploading.value.find((u) => u.key === entry.key);
        if (live) live.progress = p;
      });
      if (props.ticketId === ticketId) files.value.push(created);
      emit("changed");
    } catch (err) {
      toast.error(`${file.name}: ${toApiError(err).message}`);
    } finally {
      uploading.value = uploading.value.filter((u) => u.key !== entry.key);
    }
  }
}

/** Exposed for the editor: a file dropped there that isn't an image for the text. */
defineExpose({ upload });

const input = ref<HTMLInputElement | null>(null);
function onPicked(event: Event) {
  const target = event.target as HTMLInputElement;
  if (target.files?.length) void upload(target.files);
  target.value = ""; // the same file again is a new pick
}

const dragOver = ref(false);
function onDrop(event: DragEvent) {
  dragOver.value = false;
  if (!props.editable || !event.dataTransfer?.files.length) return;
  void upload(event.dataTransfer.files);
}

/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const deleteTarget = ref<Attachment | null>(null);
const confirmOpen = ref(false);
function askDelete(file: Attachment) {
  deleteTarget.value = file;
  confirmOpen.value = true;
}
async function remove() {
  const target = deleteTarget.value;
  if (!target) return;
  try {
    await attachmentService.remove(props.boardId, target.id);
    files.value = files.value.filter((f) => f.id !== target.id);
    toast.success(`${target.fileName} deleted`);
    emit("changed");
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404) files.value = files.value.filter((f) => f.id !== target.id);
  }
}

const isImage = (f: Attachment) => INLINE_IMAGE_TYPES.includes(f.contentType);

/** Files the app can show itself (#135); the arrows in the preview step through these. */
const previewable = computed(() => files.value.filter((f) => previewKind(f) !== null));
const previewing = ref<Attachment | null>(null);
// The file being shown was deleted (here or live): close rather than show a stale one.
watch(files, (list) => {
  if (previewing.value && !list.some((f) => f.id === previewing.value!.id)) previewing.value = null;
});
/** "PDF", "TXT": a file without a picture is recognised by its type. */
const extension = (name: string) => (name.includes(".") ? name.split(".").pop()!.slice(0, 4).toUpperCase() : "");
const date = (iso: string) => new Date(iso).toLocaleDateString(undefined, { day: "numeric", month: "short" });
</script>

<template>
  <section
    class="relative flex flex-col gap-3 rounded-xl"
    data-testid="ticket-attachments"
    @dragover.prevent="editable && (dragOver = true)"
    @dragleave="dragOver = false"
    @drop.prevent="onDrop"
  >
    <div class="flex min-h-8 items-center gap-3">
      <h3 class="flex flex-1 items-center gap-2 font-display text-[15px] font-semibold tracking-tight after:ml-1 after:h-px after:flex-1 after:bg-border">
        Attachments
        <span v-if="files.length" class="count-pill font-sans">{{ files.length }}</span>
      </h3>
      <template v-if="editable">
        <input ref="input" type="file" multiple class="hidden" data-testid="attachment-input" @change="onPicked" />
        <Button variant="ghost" size="sm" class="-mr-2 text-muted-foreground hover:text-foreground" data-testid="attachment-add" @click="input?.click()">
          <Paperclip class="size-4" /> Add file
        </Button>
      </template>
    </div>

    <!-- Tiles: a picture (or the file's type) on top, name and details under it, actions on the picture. -->
    <ul v-if="files.length" class="grid grid-cols-2 gap-3 sm:grid-cols-3">
      <li
        v-for="f in files"
        :key="f.id"
        class="group/file relative flex min-w-0 flex-col overflow-hidden rounded-xl border bg-card transition-shadow hover:shadow-lift"
        :data-testid="`attachment-${f.fileName}`"
      >
        <div class="relative flex aspect-[4/3] items-center justify-center overflow-hidden border-b bg-muted/60" aria-hidden="true">
          <img v-if="isImage(f)" :src="f.url" alt="" class="size-full object-cover transition-transform duration-200 group-hover/file:scale-[1.02] motion-reduce:transition-none" loading="lazy" />
          <div v-else class="flex flex-col items-center gap-1.5 text-muted-foreground">
            <FileText class="size-7" :stroke-width="1.5" />
            <span v-if="extension(f.fileName)" class="font-mono text-[10px] font-semibold tracking-wider">{{ extension(f.fileName) }}</span>
          </div>
        </div>
        <!-- Download first: the first link in a tile is the file itself. Shown on hover and focus with a mouse, always on touch.
             z-10: above the preview button's whole-tile click area (its ::after), which comes later and would take these clicks. -->
        <div class="absolute top-1.5 right-1.5 z-10 flex gap-1 transition-opacity [@media(hover:hover)]:opacity-0 [@media(hover:hover)]:group-hover/file:opacity-100 [@media(hover:hover)]:group-focus-within/file:opacity-100">
          <Button as="a" :href="f.url" :download="f.fileName" variant="outline" size="icon" class="size-8 bg-card/90 backdrop-blur-sm dark:bg-card/90" :aria-label="`Download ${f.fileName}`">
            <Download class="size-4" />
          </Button>
          <Button
            v-if="editable"
            variant="outline"
            size="icon"
            class="size-8 bg-card/90 backdrop-blur-sm hover:text-destructive dark:bg-card/90"
            :aria-label="`Delete ${f.fileName}`"
            data-testid="attachment-delete"
            @click="askDelete(f)"
          >
            <Trash2 class="size-4" />
          </Button>
        </div>
        <div class="min-w-0 px-2.5 pt-2 pb-2.5">
          <!-- Its click area covers the whole tile (the picture too); for keyboard and screen readers it is the name. -->
          <button
            v-if="previewKind(f)"
            type="button"
            class="block max-w-full truncate rounded-sm text-left text-[13px] font-medium outline-none after:absolute after:inset-0 after:content-[''] hover:underline focus-visible:ring-3 focus-visible:ring-ring/80"
            :aria-label="`Preview ${f.fileName}`"
            data-testid="attachment-preview-open"
            @click="previewing = f"
          >
            {{ f.fileName }}
          </button>
          <a v-else :href="f.url" :download="f.fileName" class="block truncate rounded-sm text-[13px] font-medium outline-none hover:underline focus-visible:ring-3 focus-visible:ring-ring/80">
            {{ f.fileName }}
          </a>
          <p class="mt-0.5 truncate text-xs text-muted-foreground">{{ formatSize(f.size) }} · {{ f.uploadedBy.displayName }} · {{ date(f.createdAt) }}</p>
        </div>
      </li>
      <li
        v-for="u in uploading"
        :key="u.key"
        class="flex min-w-0 flex-col overflow-hidden rounded-xl border border-dashed bg-card/60"
        data-testid="attachment-uploading"
      >
        <div class="flex aspect-[4/3] items-center justify-center text-muted-foreground">
          <Loader2 class="size-5 animate-spin" />
        </div>
        <div class="px-2.5 pb-2.5">
          <p class="truncate text-[13px] text-muted-foreground">{{ u.name }}</p>
          <div class="mt-1.5 h-1 overflow-hidden rounded-full bg-muted">
            <div class="h-full rounded-full bg-ring transition-[width]" :style="{ width: `${Math.round(u.progress * 100)}%` }" />
          </div>
          <span class="sr-only">{{ Math.round(u.progress * 100) }}%</span>
        </div>
      </li>
    </ul>

    <ul v-else-if="uploading.length" class="space-y-1">
      <li v-for="u in uploading" :key="u.key" class="flex items-center gap-2 text-sm text-muted-foreground" data-testid="attachment-uploading">
        <Loader2 class="size-4 animate-spin" />
        <span class="truncate">{{ u.name }}</span>
        <span class="ml-auto tabular-nums">{{ Math.round(u.progress * 100) }}%</span>
      </li>
    </ul>
    <p
      v-else-if="loaded && editable"
      class="flex items-center gap-2 rounded-xl border border-dashed px-4 py-3.5 text-sm text-muted-foreground"
    >
      <Upload class="size-4 shrink-0" aria-hidden="true" />
      None yet. Add files up to 25 MB, or drop them here.
    </p>
    <p v-else-if="loaded" class="text-sm text-muted-foreground">None</p>

    <!-- While files are dragged over: the whole section is the drop target. -->
    <div
      v-if="dragOver"
      class="pointer-events-none absolute -inset-2 flex items-center justify-center rounded-xl border-2 border-dashed border-ring bg-highlight/25 text-sm font-medium text-foreground dark:bg-highlight/10"
      aria-hidden="true"
    >
      Drop to attach
    </div>

    <AttachmentPreview v-model:file="previewing" :board-id="boardId" :files="previewable" />

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ deleteTarget?.fileName }}?</AlertDialogTitle>
          <AlertDialogDescription>The file is removed for everyone. {{ RESTORABLE }}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="attachment-delete-confirm" @click="remove">Delete</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </section>
</template>
