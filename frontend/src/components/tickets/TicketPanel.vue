<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import { Archive, ArchiveRestore, Loader2, Trash2 } from "@lucide/vue";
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
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { COLUMN_CATEGORY_LABELS, type Board, type BoardPermission } from "@/services/boards";
import {
  TICKET_MAX_TITLE,
  TICKET_PRIORITIES,
  ticketService,
  type Ticket,
  type TicketFields,
  type TicketPriority,
  type UserRef,
} from "@/services/tickets";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import AssigneeMenu from "@/components/tickets/AssigneeMenu.vue";
import LabelChips from "@/components/tickets/LabelChips.vue";
import LabelMenu from "@/components/tickets/LabelMenu.vue";
import type { Label as BoardLabel } from "@/services/labels";

const props = defineProps<{
  board: Board;
  /** The ticket to show, by its number on the board; null closes the panel. */
  number: number | null;
  /** Who can be assigned (enabled members and Workspace Admins). */
  assignable?: UserRef[];
  /** The board's labels, for the picker. */
  labels?: BoardLabel[];
}>();
const emit = defineEmits<{
  /** The ticket as the server now has it (edited, archived, restored). */
  changed: [ticket: Ticket];
  removed: [ticketId: string];
  /** `replace`: the link itself was bad (missing ticket), so Back mustn't return to it. */
  close: [replace?: boolean];
  /** The board's label list is out of date (a picked label was deleted meanwhile). */
  labelsStale: [];
}>();

const toast = useAppToast();
const ticket = ref<Ticket | null>(null);
const loading = ref(false);
const draft = reactive<TicketFields>({ title: "", dueDate: null, priority: null });
/**
 * The title as last committed (blur or Enter). Saves send this, not the input's live text, so picking
 * a priority while the title is half retyped doesn't save the half-typed title.
 */
const committedTitle = ref("");

const can = (p: BoardPermission) => props.board.permissions.includes(p);
const editable = computed(() => !!ticket.value && !ticket.value.isArchived && can("TicketEdit"));
const column = computed(() => props.board.columns.find((c) => c.id === ticket.value?.columnId));
function statusOf(c: Board["columns"][number] | undefined) {
  if (!c) return "";
  if (c.category === "Backlog") return c.name;
  // "Approval · Done" says what the column means; "To Do · To do" would say it twice.
  const meaning = COLUMN_CATEGORY_LABELS[c.category];
  return c.name.toLowerCase() === meaning.toLowerCase() ? c.name : `${c.name} · ${meaning}`;
}
const status = computed(() => statusOf(column.value));

function fill(from: Ticket) {
  ticket.value = from;
  draft.title = committedTitle.value = from.title;
  draft.dueDate = from.dueDate;
  draft.priority = from.priority;
}

const saving = ref(false);
let saveAgain = false;

/** Answers for a ticket the user has since left are dropped. */
let latest = 0;
async function load(number: number) {
  const request = ++latest;
  loading.value = true;
  try {
    const loaded = await ticketService.getByNumber(props.board.id, number);
    if (request === latest) fill(loaded);
  } catch (err) {
    if (request !== latest) return;
    const error = toApiError(err);
    toast.error(error.status === 404 ? "Ticket not found." : error.message);
    emit("close", true);
  } finally {
    if (request === latest) loading.value = false;
  }
}

// The board too: the view is reused between boards, and MKT-1 and HR-1 share the number 1.
watch(
  () => [props.board.id, props.number] as const,
  ([boardId, number]) => {
    saveAgain = false;
    if (number === null) {
      latest++;
      return;
    }
    if (ticket.value?.number !== number || ticket.value.boardId !== boardId) ticket.value = null;
    void load(number);
  },
  { immediate: true },
);

/**
 * Saves the fields, one request at a time. They stay editable meanwhile: an answer only overwrites a
 * field the user hasn't changed since the request went out, and a change made meanwhile is saved
 * right after (with the new version). A stale version (someone else saved first) reloads the ticket.
 */
async function save() {
  const current = ticket.value;
  if (!current || !editable.value || busy.value) return;
  if (saving.value) {
    saveAgain = true;
    return;
  }
  const sent: TicketFields = { title: committedTitle.value, dueDate: draft.dueDate || null, priority: draft.priority };
  if (sent.title === current.title && sent.dueDate === current.dueDate && sent.priority === current.priority) return;

  saving.value = true;
  try {
    const updated = await ticketService.update(current.boardId, current.id, sent, current.version);
    // Only if the panel still shows this ticket; either way the queued save below still runs.
    if (ticket.value?.id === current.id) {
      ticket.value = updated;
      if (committedTitle.value === sent.title) committedTitle.value = updated.title;
      if (draft.title.trim() === sent.title) draft.title = updated.title;
      if ((draft.dueDate || null) === sent.dueDate) draft.dueDate = updated.dueDate;
      if (draft.priority === sent.priority) draft.priority = updated.priority;
    }
    emit("changed", updated);
  } catch (err) {
    saveAgain = false;
    const error = toApiError(err);
    if (error.code === "TICKET_CHANGED") {
      toast.error("Someone else changed this ticket at the same time. It's reloaded: make your change again.");
      await reload(current);
    } else if (error.status === 404) {
      toast.error("This ticket was deleted.");
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else {
      toast.error(error.message);
      if (ticket.value?.id === current.id) fill(ticket.value);
    }
  } finally {
    saving.value = false;
  }
  if (saveAgain) {
    saveAgain = false;
    await save();
  }
}

async function reload(stale: Ticket) {
  try {
    const fresh = await ticketService.get(stale.boardId, stale.id);
    emit("changed", fresh);
    if (ticket.value?.id === stale.id) fill(fresh);
  } catch {
    if (ticket.value?.id === stale.id) emit("close");
  }
}

/** Like reload, but keeps what is being typed: for changes that didn't touch the fields. */
async function refresh(stale: Ticket) {
  try {
    const fresh = await ticketService.get(stale.boardId, stale.id);
    emit("changed", fresh);
    if (ticket.value?.id === stale.id) ticket.value = fresh;
  } catch {
    // The next action reports what is wrong.
  }
}

function onTitleEnter(event: KeyboardEvent) {
  if (event.isComposing) return; // confirming an IME candidate
  event.preventDefault();
  (event.target as HTMLInputElement).blur();
}

function onTitleBlur() {
  if (!draft.title.trim()) {
    draft.title = committedTitle.value; // an emptied title is put back, never sent
    return;
  }
  committedTitle.value = draft.title.trim();
  void save();
}

function onPriority(value: unknown) {
  draft.priority = value === "none" ? null : (value as TicketPriority);
  void save();
}

function onDueDate(value: string | number) {
  draft.dueDate = String(value) || null;
  void save();
}

function clearDueDate() {
  draft.dueDate = null;
  void save();
}

const busy = ref(false);

/** A new status: the bottom of that column. The way back to the backlog; the board also drags. */
async function onStatus(value: unknown) {
  const current = ticket.value;
  const columnId = String(value);
  // Not while a save runs, like archive: the move changes the version that save is about to send.
  if (!current || !editable.value || busy.value || saving.value || columnId === current.columnId) return;
  busy.value = true;
  try {
    const moved = await ticketService.move(current.boardId, current.id, columnId, null, null);
    if (ticket.value?.id === current.id) ticket.value = moved; // the fields haven't changed: keep the draft
    emit("changed", moved);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else if (error.status === 409) {
      await reload(current); // archived meanwhile: show it as it is now (read-only)
    }
  } finally {
    busy.value = false;
  }
  // A title committed while the move ran was skipped (busy): save it now, with the version the move returned.
  void save();
}

/** Like a status change: not a field edit, so it waits for a running save and is never queued with one. */
async function onToggleAssignee(userId: string, assign: boolean) {
  const current = ticket.value;
  if (!current || !editable.value || busy.value || saving.value) return;
  busy.value = true;
  try {
    const updated = assign
      ? await ticketService.assign(current.boardId, current.id, userId)
      : await ticketService.unassign(current.boardId, current.id, userId);
    if (ticket.value?.id === current.id) ticket.value = updated; // the fields haven't changed: keep the draft
    emit("changed", updated);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else if (error.status === 409) {
      await reload(current);
    }
  } finally {
    busy.value = false;
  }
  void save(); // a title committed meanwhile was skipped
}

/** Like assignees: waits for a running save, then saves a title committed meanwhile. */
async function onToggleLabel(labelId: string, add: boolean) {
  const current = ticket.value;
  if (!current || !editable.value || busy.value || saving.value) return;
  busy.value = true;
  try {
    const updated = add
      ? await ticketService.addLabel(current.boardId, current.id, labelId)
      : await ticketService.removeLabel(current.boardId, current.id, labelId);
    if (ticket.value?.id === current.id) ticket.value = updated;
    emit("changed", updated);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else if (error.code === "LABEL_NOT_FOUND") {
      emit("labelsStale");
      await refresh(current); // its chips may still show the deleted label
    } else if (error.status === 409) {
      await reload(current);
    }
  } finally {
    busy.value = false;
  }
  void save();
}

async function setArchived(archived: boolean) {
  const current = ticket.value;
  // Not while a save runs: its answer, arriving last, would undo the archive on screen.
  if (!current || busy.value || saving.value) return;
  busy.value = true;
  try {
    const updated = archived
      ? await ticketService.archive(current.boardId, current.id)
      : await ticketService.restore(current.boardId, current.id);
    if (ticket.value?.id === current.id) fill(updated);
    emit("changed", updated);
    toast.success(archived ? `${updated.key} archived` : `${updated.key} restored`);
  } catch (err) {
    toast.error(toApiError(err).message);
  } finally {
    busy.value = false;
  }
}

/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const confirmDelete = ref(false);
async function remove() {
  const current = ticket.value;
  if (!current || saving.value) return;
  busy.value = true;
  try {
    await ticketService.remove(current.boardId, current.id);
    toast.success(`${current.key} deleted`);
    emit("removed", current.id);
    emit("close");
  } catch (err) {
    toast.error(toApiError(err).message);
  } finally {
    busy.value = false;
  }
}

const created = computed(() =>
  ticket.value
    ? `Created by ${ticket.value.createdBy.displayName} on ${new Date(ticket.value.createdAt).toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" })}`
    : "",
);
</script>

<template>
  <Sheet :open="number !== null" @update:open="(open) => !open && emit('close')">
    <SheetContent class="w-full gap-0 sm:max-w-lg" data-testid="ticket-panel">
      <template v-if="ticket">
        <SheetHeader class="gap-1 border-b pr-12">
          <div class="flex items-center gap-2">
            <Badge variant="outline" class="font-mono" data-testid="ticket-key">{{ ticket.key }}</Badge>
            <Badge v-if="ticket.isArchived" variant="secondary">Archived</Badge>
            <Loader2 v-if="saving" class="size-4 animate-spin text-muted-foreground" aria-label="Saving" />
          </div>
          <SheetTitle class="sr-only">{{ ticket.key }} {{ ticket.title }}</SheetTitle>
          <SheetDescription class="sr-only">Ticket details. Changes save by themselves.</SheetDescription>
          <Input
            v-model="draft.title"
            :maxlength="TICKET_MAX_TITLE"
            :readonly="!editable"
            aria-label="Title"
            class="-ml-3 h-auto border-transparent bg-transparent px-3 py-1 text-lg font-semibold shadow-none hover:border-input focus-visible:border-input md:text-lg dark:bg-transparent"
            data-testid="ticket-title"
            @blur="onTitleBlur"
            @keydown.enter="onTitleEnter"
          />
        </SheetHeader>

        <div class="flex flex-1 flex-col gap-5 overflow-y-auto p-4">
          <dl class="grid grid-cols-[7rem_1fr] items-center gap-x-3 gap-y-4 text-sm">
            <dt class="text-muted-foreground">Status</dt>
            <dd>
              <Select v-if="editable" :model-value="ticket.columnId" :disabled="busy || saving" @update:model-value="onStatus">
                <SelectTrigger size="sm" class="w-56" aria-label="Status" data-testid="ticket-status-select">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem v-for="c in board.columns" :key="c.id" :value="c.id">{{ statusOf(c) }}</SelectItem>
                </SelectContent>
              </Select>
              <span v-else data-testid="ticket-status">{{ status }}</span>
            </dd>

            <dt class="text-muted-foreground">Assignees</dt>
            <dd class="flex min-w-0 items-center gap-2" data-testid="ticket-assignees">
              <AssigneeMenu
                v-if="editable"
                :assignees="ticket.assignees"
                :options="assignable ?? []"
                :disabled="busy || saving"
                @toggle="onToggleAssignee"
              >
                <Button variant="outline" size="sm" class="h-auto min-h-8 max-w-full justify-start py-1" data-testid="ticket-assignees-button">
                  <AssigneeAvatars v-if="ticket.assignees.length" :assignees="ticket.assignees" :max="5" />
                  <span class="truncate">{{ ticket.assignees.length ? ticket.assignees.map((a) => a.displayName).join(", ") : "Assign" }}</span>
                </Button>
              </AssigneeMenu>
              <span v-else class="truncate">
                {{ ticket.assignees.map((a) => (a.isDisabled ? `${a.displayName} (disabled)` : a.displayName)).join(", ") || "Nobody" }}
              </span>
            </dd>

            <dt class="text-muted-foreground">Labels</dt>
            <dd class="min-w-0" data-testid="ticket-labels">
              <LabelMenu
                v-if="editable"
                :selected="ticket.labels"
                :options="labels ?? []"
                :disabled="busy || saving"
                @toggle="onToggleLabel"
              >
                <Button variant="outline" size="sm" class="h-auto min-h-8 max-w-full justify-start py-1" data-testid="ticket-labels-button">
                  <LabelChips v-if="ticket.labels.length" :labels="ticket.labels" />
                  <span v-else>Add labels</span>
                </Button>
              </LabelMenu>
              <LabelChips v-else-if="ticket.labels.length" :labels="ticket.labels" />
              <span v-else class="text-muted-foreground">None</span>
            </dd>

            <dt><Label for="ticket-due" class="font-normal text-muted-foreground">Due date</Label></dt>
            <dd class="flex items-center gap-2">
              <Input
                id="ticket-due"
                type="date"
                class="w-44"
                :model-value="draft.dueDate ?? ''"
                :disabled="!editable"
                data-testid="ticket-due"
                @change="onDueDate(($event.target as HTMLInputElement).value)"
              />
              <Button v-if="draft.dueDate && editable" variant="ghost" size="sm" data-testid="ticket-due-clear" @click="clearDueDate">
                Clear
              </Button>
            </dd>

            <dt class="text-muted-foreground">Priority</dt>
            <dd>
              <Select :model-value="draft.priority ?? 'none'" :disabled="!editable" @update:model-value="onPriority">
                <SelectTrigger size="sm" class="w-44" aria-label="Priority" data-testid="ticket-priority">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="none">No priority</SelectItem>
                  <SelectItem v-for="p in TICKET_PRIORITIES" :key="p" :value="p">{{ p }}</SelectItem>
                </SelectContent>
              </Select>
            </dd>
          </dl>

          <p class="text-xs text-muted-foreground">{{ created }}</p>
        </div>

        <div class="flex flex-wrap items-center justify-end gap-2 border-t p-4">
          <template v-if="can('TicketEdit')">
            <Button v-if="ticket.isArchived" variant="outline" size="sm" :disabled="busy || saving" data-testid="ticket-restore" @click="setArchived(false)">
              <ArchiveRestore class="size-4" /> Restore
            </Button>
            <Button v-else variant="outline" size="sm" :disabled="busy || saving" data-testid="ticket-archive" @click="setArchived(true)">
              <Archive class="size-4" /> Archive
            </Button>
          </template>
          <Button
            v-if="can('TicketDelete')"
            variant="outline"
            size="sm"
            class="text-destructive hover:text-destructive"
            :disabled="busy || saving"
            data-testid="ticket-delete"
            @click="confirmDelete = true"
          >
            <Trash2 class="size-4" /> Delete
          </Button>
        </div>
      </template>

      <div v-else class="flex flex-col gap-3 p-4" data-testid="ticket-panel-loading">
        <SheetTitle class="sr-only">Loading ticket</SheetTitle>
        <SheetDescription class="sr-only">The ticket is loading.</SheetDescription>
        <Skeleton class="h-5 w-20" />
        <Skeleton class="h-7 w-3/4" />
        <Skeleton class="h-4 w-1/2" />
      </div>
    </SheetContent>
  </Sheet>

  <AlertDialog v-model:open="confirmDelete">
    <AlertDialogContent>
      <AlertDialogHeader>
        <AlertDialogTitle>Delete {{ ticket?.key }}?</AlertDialogTitle>
        <AlertDialogDescription>
          The ticket and its history are removed for good. Archive it instead to keep it out of sight.
        </AlertDialogDescription>
      </AlertDialogHeader>
      <AlertDialogFooter>
        <AlertDialogCancel>Cancel</AlertDialogCancel>
        <AlertDialogAction
          class="bg-destructive text-white hover:bg-destructive/90"
          data-testid="confirm-delete-ticket"
          @click="remove"
        >
          Delete
        </AlertDialogAction>
      </AlertDialogFooter>
    </AlertDialogContent>
  </AlertDialog>
</template>
