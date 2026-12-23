<script setup lang="ts">
import type { UserRef } from "@/services/tickets";
import { computed, ref, watch } from "vue";
import { ChevronDown, Loader2, Pencil, Trash2 } from "@lucide/vue";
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
import { RESTORABLE } from "@/lib/deletions";
import { toApiError } from "@/lib/apiError";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { fullDateTime, relativeTime } from "@/lib/relativeTime";
import { buildTimeline } from "@/lib/timeline";
import { AUTOMATION, type TicketActivity } from "@/lib/activity";
import { COMMENT_MAX_BODY, commentService, type Comment } from "@/services/comments";
import { ticketService } from "@/services/tickets";
import { vAutoAnimate } from "@/lib/autoAnimate";
import { lazyComponent } from "@/lib/lazyComponent";

// Tiptap: the same chunk as the description editor, loaded with the first editor the panel shows.
const CommentEditor = lazyComponent(() => import("@/components/tickets/CommentEditor.vue"));

const props = defineProps<{
  boardId: string;
  ticketId: string;
  /** May write comments here (TicketComment, and the ticket isn't archived). Edit and delete follow each comment's own flags. */
  canComment: boolean;
  /** Changes whenever the ticket does (its version and update time): the changes list is read again. */
  revision: string;
  /** Who a comment can @mention (#94): people who can be on the board. */
  people?: UserRef[];
}>();

const toast = useAppToast();
const comments = ref<Comment[]>([]);
const loaded = ref(false);
/** The composer's HTML, null while empty. */
const draft = ref<string | null>(null);
/** The comment being edited in place. */
const editing = ref<string | null>(null);

const activity = ref<TicketActivity[]>([]);
/** Folded runs of changes the user opened. */
const expanded = ref(new Set<string>());
const entries = computed(() => buildTimeline(comments.value, activity.value, expanded.value));

let request = 0;
async function load() {
  const current = ++request;
  const currentActivity = ++activityRequest;
  // Apart, so changes that can't be read never hide the comments (and the other way round).
  const [list, changes] = await Promise.allSettled([
    commentService.list(props.boardId, props.ticketId),
    ticketService.activity(props.boardId, props.ticketId),
  ]);
  if (current === request) {
    if (list.status === "fulfilled") comments.value = list.value;
    else toast.error(toApiError(list.reason).message);
    loaded.value = true;
  }
  // A loadActivity started after this one has newer changes: keep those.
  if (currentActivity === activityRequest && changes.status === "fulfilled") activity.value = changes.value;
}

let activityRequest = 0;
/** Only the changes: after an edit in the panel, which doesn't touch the comments. Errors stay quiet (the edit itself reported). */
async function loadActivity() {
  const current = ++activityRequest;
  const ticketId = props.ticketId;
  try {
    const changes = await ticketService.activity(props.boardId, ticketId);
    if (current === activityRequest && props.ticketId === ticketId) activity.value = changes;
  } catch {
    // The next edit or reload tries again.
  }
}
watch(() => [props.boardId, props.ticketId, props.canComment], (now, before) => {
  const sameTicket = before && now[0] === before[0] && now[1] === before[1];
  if (!sameTicket) {
    loaded.value = false;
    comments.value = [];
    draft.value = null;
    editing.value = null;
    activity.value = [];
    expanded.value = new Set();
  }
  if (!now[2]) editing.value = null; // archived meanwhile: nothing can be saved any more
  void load(); // archived or restored: the edit and delete flags changed too
}, { immediate: true });

watch(() => props.revision, (now, before) => {
  if (before !== undefined && now !== before) void loadActivity();
});

defineExpose({ reload: load });

function expand(key: string) {
  expanded.value = new Set([...expanded.value, key]);
}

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
    void loadActivity(); // "deleted a comment" is a change of its own
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404) comments.value = comments.value.filter((c) => c.id !== target.id);
  }
}
</script>

<template>
  <section class="flex flex-col gap-4" data-testid="ticket-timeline">
    <h3 class="flex items-center gap-3 font-display text-[15px] font-semibold tracking-tight after:h-px after:flex-1 after:bg-border">Activity</h3>

    <div v-if="canComment" class="space-y-1">
      <CommentEditor :key="ticketId" ref="composer" :people="people" @update:content="(html) => (draft = html)" @submit="post">
        <span class="hidden text-xs text-muted-foreground sm:inline">Ctrl + Enter</span>
        <Button size="sm" :disabled="!draft || posting || tooLong(draft)" data-testid="comment-post" @click="post">
          <Loader2 v-if="posting" class="size-4 animate-spin" />
          Comment
        </Button>
      </CommentEditor>
      <p v-if="tooLong(draft)" class="text-sm text-destructive">This comment is too long.</p>
    </div>

    <!--
      One rail down the left: comments hang off it with their author's avatar and sit on a card (they are
      what people come to read), changes are quiet one-liners with a dot on the rail.
    -->
    <!-- A comment added or deleted, here or by someone else, slides in or out (#174). -->
    <ul
      v-if="entries.length"
      v-auto-animate
      class="relative flex flex-col gap-3 before:absolute before:top-3 before:bottom-3 before:left-[13.5px] before:w-px before:bg-border"
    >
      <template v-for="entry in entries" :key="entry.key">
      <li v-if="entry.kind === 'change'" class="relative flex items-baseline gap-3 text-[13px] leading-5 text-muted-foreground" :data-testid="`change-${entry.key}`">
        <span class="flex w-7 shrink-0 justify-center self-stretch pt-1.75" aria-hidden="true">
          <span class="size-1.5 rounded-full bg-muted-foreground/60 ring-4 ring-background" />
        </span>
        <p class="min-w-0 flex-1">
          <span class="font-medium text-foreground">{{ entry.activity.actor?.displayName ?? AUTOMATION }}</span>
          {{ entry.text }}
          <time class="whitespace-nowrap text-xs text-muted-foreground" :datetime="entry.activity.createdAt" :title="fullDateTime(entry.activity.createdAt)">
            · {{ relativeTime(entry.activity.createdAt) }}
          </time>
        </p>
      </li>
      <li v-else-if="entry.kind === 'fold'" class="relative flex gap-3">
        <span class="w-7 shrink-0" aria-hidden="true" />
        <Button variant="ghost" size="sm" class="-ml-2.5 h-7 px-2.5 text-[13px] text-muted-foreground hover:text-foreground" data-testid="timeline-fold" @click="expand(entry.key)">
          <ChevronDown class="size-4" /> {{ entry.count }} more changes
        </Button>
      </li>
      <li v-else class="group/comment relative flex gap-3 py-1" :data-testid="`comment-${entry.comment.id}`">
        <UserAvatar
          :name="entry.comment.author.displayName"
          :url="entry.comment.author.avatarUrl"
          :class="['mt-0.5 size-7 text-[11px] ring-4 ring-background', entry.comment.author.isDisabled && 'opacity-50']"
          aria-hidden="true"
        />
        <div class="min-w-0 flex-1 rounded-xl border bg-card px-3.5 pt-2 pb-2.5 dark:bg-card/70">
          <div class="flex min-h-7 items-center gap-2 text-sm">
            <span class="truncate font-medium" :class="{ 'line-through opacity-60': entry.comment.author.isDisabled }">
              {{ entry.comment.author.displayName }}<span v-if="entry.comment.author.isDisabled" class="sr-only"> (disabled)</span>
            </span>
            <time class="shrink-0 text-xs text-muted-foreground" :datetime="entry.comment.createdAt" :title="fullDateTime(entry.comment.createdAt)">
              {{ relativeTime(entry.comment.createdAt) }}
            </time>
            <span v-if="entry.comment.editedAt" class="shrink-0 text-xs text-muted-foreground" :title="`Edited ${fullDateTime(entry.comment.editedAt)}`">(edited)</span>
            <!-- Shown on hover and focus where there is a mouse; always on touch screens, which have no hover. -->
            <span class="-mr-2 ml-auto flex shrink-0 items-center transition-opacity [@media(hover:hover)]:opacity-0 [@media(hover:hover)]:group-hover/comment:opacity-100 [@media(hover:hover)]:group-focus-within/comment:opacity-100">
              <Button
                v-if="entry.comment.canEdit && editing !== entry.comment.id"
                variant="ghost"
                size="icon"
                class="size-7 text-muted-foreground hover:text-foreground"
                aria-label="Edit comment"
                data-testid="comment-edit"
                @click="startEdit(entry.comment)"
              >
                <Pencil class="size-3.5" />
              </Button>
              <Button
                v-if="entry.comment.canDelete"
                variant="ghost"
                size="icon"
                class="size-7 text-muted-foreground hover:bg-destructive/10 hover:text-destructive"
                aria-label="Delete comment"
                data-testid="comment-delete"
                @click="askDelete(entry.comment)"
              >
                <Trash2 class="size-3.5" />
              </Button>
            </span>
          </div>
          <CommentEditor
            v-if="editing === entry.comment.id"
            class="mt-1"
            :people="people"
            :content="entry.comment.body"
            cancellable
            testid="comment-edit-editor"
            @update:content="(html) => (editDraft = html)"
            @submit="saveEdit(entry.comment)"
            @cancel="editing = null"
          >
            <Button variant="ghost" size="sm" @click="editing = null">Cancel</Button>
            <Button size="sm" :disabled="!editDraft || savingEdit || tooLong(editDraft)" data-testid="comment-save" @click="saveEdit(entry.comment)">
              Save
            </Button>
          </CommentEditor>
          <!-- Sanitized by the server against the comment allowlist (security#Rich text). -->
          <div v-else class="rich-text" data-testid="comment-body" v-html="entry.comment.body" />
        </div>
      </li>
      </template>
    </ul>
    <p v-else-if="loaded" class="text-sm text-muted-foreground">Nothing yet.</p>

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete this comment?</AlertDialogTitle>
          <AlertDialogDescription>It is removed for everyone. {{ RESTORABLE }}</AlertDialogDescription>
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
