<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Download, FileText, Loader2, Paperclip, Trash2 } from "@lucide/vue";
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
const date = (iso: string) => new Date(iso).toLocaleDateString(undefined, { day: "numeric", month: "short" });
</script>

<template>
  <section
    class="space-y-2 rounded-md"
    :class="{ 'outline-2 outline-dashed outline-ring': dragOver }"
    data-testid="ticket-attachments"
    @dragover.prevent="editable && (dragOver = true)"
    @dragleave="dragOver = false"
    @drop.prevent="onDrop"
  >
    <div class="flex items-center justify-between">
      <h3 class="text-sm text-muted-foreground">Attachments</h3>
      <template v-if="editable">
        <input ref="input" type="file" multiple class="hidden" data-testid="attachment-input" @change="onPicked" />
        <Button variant="ghost" size="sm" data-testid="attachment-add" @click="input?.click()">
          <Paperclip class="size-4" /> Add file
        </Button>
      </template>
    </div>

    <ul v-if="files.length" class="divide-y rounded-md border">
      <li v-for="f in files" :key="f.id" class="flex items-center gap-3 p-2" :data-testid="`attachment-${f.fileName}`">
        <button
          v-if="isImage(f)"
          type="button"
          class="shrink-0 rounded focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none"
          tabindex="-1"
          aria-hidden="true"
          @click="previewing = f"
        >
          <img :src="f.url" alt="" class="size-10 rounded object-cover" loading="lazy" />
        </button>
        <FileText v-else class="size-10 shrink-0 p-2 text-muted-foreground" />
        <div class="min-w-0 flex-1">
          <button
            v-if="previewKind(f)"
            type="button"
            class="block max-w-full truncate text-left text-sm font-medium hover:underline"
            :aria-label="`Preview ${f.fileName}`"
            data-testid="attachment-preview-open"
            @click="previewing = f"
          >
            {{ f.fileName }}
          </button>
          <a v-else :href="f.url" :download="f.fileName" class="block truncate text-sm font-medium hover:underline">
            {{ f.fileName }}
          </a>
          <p class="truncate text-xs text-muted-foreground">{{ formatSize(f.size) }} · {{ f.uploadedBy.displayName }} · {{ date(f.createdAt) }}</p>
        </div>
        <Button as="a" :href="f.url" :download="f.fileName" variant="ghost" size="icon" class="size-8" :aria-label="`Download ${f.fileName}`">
          <Download class="size-4" />
        </Button>
        <Button v-if="editable" variant="ghost" size="icon" class="size-8" :aria-label="`Delete ${f.fileName}`" data-testid="attachment-delete" @click="askDelete(f)">
          <Trash2 class="size-4" />
        </Button>
      </li>
    </ul>
    <p v-else-if="loaded && !uploading.length" class="text-sm text-muted-foreground">
      {{ editable ? "None yet. Add files up to 25 MB, or drop them here." : "None" }}
    </p>

    <ul v-if="uploading.length" class="space-y-1">
      <li v-for="u in uploading" :key="u.key" class="flex items-center gap-2 text-sm text-muted-foreground" data-testid="attachment-uploading">
        <Loader2 class="size-4 animate-spin" />
        <span class="truncate">{{ u.name }}</span>
        <span class="ml-auto tabular-nums">{{ Math.round(u.progress * 100) }}%</span>
      </li>
    </ul>

    <AttachmentPreview v-model:file="previewing" :board-id="boardId" :files="previewable" />

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ deleteTarget?.fileName }}?</AlertDialogTitle>
          <AlertDialogDescription>The file is removed for everyone. This can't be undone.</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="attachment-delete-confirm" @click="remove">Delete</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </section>
</template>
