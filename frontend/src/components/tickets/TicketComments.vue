<script setup lang="ts">
import { defineAsyncComponent, ref, watch } from "vue";
import { Loader2, Pencil, Trash2 } from "@lucide/vue";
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
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { initials } from "@/lib/initials";
import { fullDateTime, relativeTime } from "@/lib/relativeTime";
import { COMMENT_MAX_BODY, commentService, type Comment } from "@/services/comments";

// Tiptap: the same chunk as the description editor, loaded with the first editor the panel shows.
const CommentEditor = defineAsyncComponent(() => import("@/components/tickets/CommentEditor.vue"));

const props = defineProps<{
  boardId: string;
  ticketId: string;
  /** May write comments here (TicketComment, and the ticket isn't archived). Edit and delete follow each comment's own flags. */
  canComment: boolean;
}>();

const toast = useAppToast();
const comments = ref<Comment[]>([]);
const loaded = ref(false);
/** The composer's HTML, null while empty. */
const draft = ref<string | null>(null);
/** The comment being edited in place. */
const editing = ref<string | null>(null);

let request = 0;
async function load() {
  const current = ++request;
  try {
    const list = await commentService.list(props.boardId, props.ticketId);
    if (current === request) comments.value = list;
  } catch (err) {
    if (current === request) toast.error(toApiError(err).message);
  } finally {
    if (current === request) loaded.value = true;
  }
}
watch(() => [props.boardId, props.ticketId, props.canComment], (now, before) => {
  const sameTicket = before && now[0] === before[0] && now[1] === before[1];
  if (!sameTicket) {
    loaded.value = false;
    comments.value = [];
    draft.value = null;
    editing.value = null;
  }
  if (!now[2]) editing.value = null; // archived meanwhile: nothing can be saved any more
  void load(); // archived or restored: the edit and delete flags changed too
}, { immediate: true });

defineExpose({ reload: load });

const composer = ref<{ clear: () => void } | null>(null);
const posting = ref(false);

/** The field's own reason when the server gives one ("This comment is too long."), not "Some fields are invalid." */
function message(err: unknown) {
  const error = toApiError(err);
  return error.fieldErrors.body?.[0] ?? error.message;
}

const tooLong = (html: string | null) => (html?.length ?? 0) > COMMENT_MAX_BODY;

async function post() {
  const body = draft.value;
  if (!body || posting.value || tooLong(body)) return;
  const ticketId = props.ticketId;
  posting.value = true;
  try {
    const created = await commentService.add(props.boardId, ticketId, body);
    if (props.ticketId !== ticketId) return;
    comments.value.unshift(created);
    composer.value?.clear();
    draft.value = null;
  } catch (err) {
    toast.error(message(err));
  } finally {
    posting.value = false;
  }
}

const editDraft = ref<string | null>(null);
const savingEdit = ref(false);

function startEdit(comment: Comment) {
  editing.value = comment.id;
  editDraft.value = comment.body;
}

async function saveEdit(comment: Comment) {
  const body = editDraft.value;
  if (!body || savingEdit.value || tooLong(body)) return;
  if (body === comment.body) {
    editing.value = null;
    return;
  }
  savingEdit.value = true;
  try {
    const updated = await commentService.edit(props.boardId, comment.id, body);
    comments.value = comments.value.map((c) => (c.id === updated.id ? updated : c));
    editing.value = null;
  } catch (err) {
    const error = toApiError(err);
    toast.error(message(err));
    if (error.status === 404) {
      comments.value = comments.value.filter((c) => c.id !== comment.id);
      editing.value = null;
    }
  } finally {
    savingEdit.value = false;
  }
}

/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const deleteTarget = ref<Comment | null>(null);
const confirmOpen = ref(false);
function askDelete(comment: Comment) {
  deleteTarget.value = comment;
  confirmOpen.value = true;
}
async function remove() {
  const target = deleteTarget.value;
  if (!target) return;
  try {
    await commentService.remove(props.boardId, target.id);
    comments.value = comments.value.filter((c) => c.id !== target.id);
    toast.success("Comment deleted");
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404) comments.value = comments.value.filter((c) => c.id !== target.id);
  }
}
</script>

<template>
  <section class="space-y-3" data-testid="ticket-comments">
    <h3 class="text-sm text-muted-foreground">Comments</h3>

    <div v-if="canComment" class="space-y-1">
      <CommentEditor :key="ticketId" ref="composer" @update:content="(html) => (draft = html)" @submit="post">
        <span class="hidden text-xs text-muted-foreground sm:inline">Ctrl + Enter</span>
        <Button size="sm" :disabled="!draft || posting || tooLong(draft)" data-testid="comment-post" @click="post">
          <Loader2 v-if="posting" class="size-4 animate-spin" />
          Comment
        </Button>
      </CommentEditor>
      <p v-if="tooLong(draft)" class="text-sm text-destructive">This comment is too long.</p>
    </div>

    <ul v-if="comments.length" class="space-y-4">
      <li v-for="c in comments" :key="c.id" class="flex gap-3" :data-testid="`comment-${c.id}`">
        <span
          :class="[
            'flex size-7 shrink-0 items-center justify-center rounded-full bg-primary/15 text-[11px] font-semibold',
            c.author.isDisabled && 'opacity-50',
          ]"
          aria-hidden="true"
        >{{ initials(c.author.displayName) }}</span>
        <div class="min-w-0 flex-1 space-y-1">
          <div class="flex items-center gap-2 text-sm">
            <span class="truncate font-medium" :class="{ 'line-through opacity-60': c.author.isDisabled }">
              {{ c.author.displayName }}<span v-if="c.author.isDisabled" class="sr-only"> (disabled)</span>
            </span>
            <time class="shrink-0 text-xs text-muted-foreground" :datetime="c.createdAt" :title="fullDateTime(c.createdAt)">
              {{ relativeTime(c.createdAt) }}
            </time>
            <span v-if="c.editedAt" class="shrink-0 text-xs text-muted-foreground" :title="`Edited ${fullDateTime(c.editedAt)}`">(edited)</span>
            <span class="ml-auto flex shrink-0 items-center">
              <Button
                v-if="c.canEdit && editing !== c.id"
                variant="ghost"
                size="icon"
                class="size-7"
                aria-label="Edit comment"
                data-testid="comment-edit"
                @click="startEdit(c)"
              >
                <Pencil class="size-3.5" />
              </Button>
              <Button
                v-if="c.canDelete"
                variant="ghost"
                size="icon"
                class="size-7"
                aria-label="Delete comment"
                data-testid="comment-delete"
                @click="askDelete(c)"
              >
                <Trash2 class="size-3.5" />
              </Button>
            </span>
          </div>
          <CommentEditor
            v-if="editing === c.id"
            :content="c.body"
            cancellable
            testid="comment-edit-editor"
            @update:content="(html) => (editDraft = html)"
            @submit="saveEdit(c)"
            @cancel="editing = null"
          >
            <Button variant="ghost" size="sm" @click="editing = null">Cancel</Button>
            <Button size="sm" :disabled="!editDraft || savingEdit || tooLong(editDraft)" data-testid="comment-save" @click="saveEdit(c)">
              Save
            </Button>
          </CommentEditor>
          <!-- Sanitized by the server against the comment allowlist (security#Rich text). -->
          <div v-else class="rich-text" data-testid="comment-body" v-html="c.body" />
        </div>
      </li>
    </ul>
    <p v-else-if="loaded" class="text-sm text-muted-foreground">No comments yet.</p>

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete this comment?</AlertDialogTitle>
          <AlertDialogDescription>It is removed for everyone. This can't be undone.</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction class="bg-destructive text-white hover:bg-destructive/90" data-testid="comment-delete-confirm" @click="remove">
            Delete
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </section>
</template>
