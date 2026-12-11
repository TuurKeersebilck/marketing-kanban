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
} from "@/services/tickets";

const props = defineProps<{
  board: Board;
  /** The ticket to show, by its number on the board; null closes the panel. */
  number: number | null;
}>();
const emit = defineEmits<{
  /** The ticket as the server now has it (edited, archived, restored). */
  changed: [ticket: Ticket];
  removed: [ticketId: string];
  close: [];
}>();

const toast = useAppToast();
const ticket = ref<Ticket | null>(null);
const loading = ref(false);
const draft = reactive<TicketFields>({ title: "", dueDate: null, priority: null });

const can = (p: BoardPermission) => props.board.permissions.includes(p);
const editable = computed(() => !!ticket.value && !ticket.value.isArchived && can("TicketEdit"));
const column = computed(() => props.board.columns.find((c) => c.id === ticket.value?.columnId));
const status = computed(() => {
  const c = column.value;
  if (!c) return "";
  if (c.category === "Backlog") return c.name;
  // "Approval · Done" says what the column means; "To Do · To do" would say it twice.
  const meaning = COLUMN_CATEGORY_LABELS[c.category];
  return c.name.toLowerCase() === meaning.toLowerCase() ? c.name : `${c.name} · ${meaning}`;
});

function fill(from: Ticket) {
  ticket.value = from;
  draft.title = from.title;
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
    emit("close");
  } finally {
    if (request === latest) loading.value = false;
  }
}

watch(
  () => props.number,
  (number) => {
    saveAgain = false;
    if (number === null) {
      latest++;
      return;
    }
    if (ticket.value?.number !== number) ticket.value = null;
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
  if (!current || !editable.value) return;
  if (!draft.title.trim()) return; // an emptied title is put back on blur, never sent
  if (saving.value) {
    saveAgain = true;
    return;
  }
  const sent: TicketFields = { title: draft.title.trim(), dueDate: draft.dueDate || null, priority: draft.priority };
  if (sent.title === current.title && sent.dueDate === current.dueDate && sent.priority === current.priority) return;

  saving.value = true;
  try {
    const updated = await ticketService.update(props.board.id, current.id, sent, current.version);
    if (ticket.value?.id !== current.id) return; // the panel moved on to another ticket
    ticket.value = updated;
    if (draft.title.trim() === sent.title) draft.title = updated.title;
    if ((draft.dueDate || null) === sent.dueDate) draft.dueDate = updated.dueDate;
    if (draft.priority === sent.priority) draft.priority = updated.priority;
    emit("changed", updated);
  } catch (err) {
    saveAgain = false;
    const error = toApiError(err);
    if (error.code === "TICKET_CHANGED") {
      toast.error("Someone else changed this ticket at the same time. It's reloaded: make your change again.");
      await reload(current.id);
    } else if (error.status === 404) {
      toast.error("This ticket was deleted.");
      emit("removed", current.id);
      emit("close");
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

async function reload(ticketId: string) {
  try {
    const fresh = await ticketService.get(props.board.id, ticketId);
    if (ticket.value?.id !== ticketId) return;
    fill(fresh);
    emit("changed", fresh);
  } catch {
    emit("close");
  }
}

function onTitleBlur() {
  if (!draft.title.trim() && ticket.value) draft.title = ticket.value.title;
  else void save();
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
async function setArchived(archived: boolean) {
  const current = ticket.value;
  if (!current || busy.value) return;
  busy.value = true;
  try {
    const updated = archived
      ? await ticketService.archive(props.board.id, current.id)
      : await ticketService.restore(props.board.id, current.id);
    fill(updated);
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
  if (!current) return;
  busy.value = true;
  try {
    await ticketService.remove(props.board.id, current.id);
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
            @keydown.enter.prevent="($event.target as HTMLInputElement).blur()"
          />
        </SheetHeader>

        <div class="flex flex-1 flex-col gap-5 overflow-y-auto p-4">
          <dl class="grid grid-cols-[7rem_1fr] items-center gap-x-3 gap-y-4 text-sm">
            <dt class="text-muted-foreground">Status</dt>
            <dd data-testid="ticket-status">{{ status }}</dd>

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
            <Button v-if="ticket.isArchived" variant="outline" size="sm" :disabled="busy" data-testid="ticket-restore" @click="setArchived(false)">
              <ArchiveRestore class="size-4" /> Restore
            </Button>
            <Button v-else variant="outline" size="sm" :disabled="busy" data-testid="ticket-archive" @click="setArchived(true)">
              <Archive class="size-4" /> Archive
            </Button>
          </template>
          <Button
            v-if="can('TicketDelete')"
            variant="outline"
            size="sm"
            class="text-destructive hover:text-destructive"
            :disabled="busy"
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
