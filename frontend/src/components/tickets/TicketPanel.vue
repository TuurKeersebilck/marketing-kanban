<script setup lang="ts">
import { computed, defineAsyncComponent, onBeforeUnmount, reactive, ref, watch } from "vue";
import { until } from "@vueuse/core";
import { Archive, ArchiveRestore, Check, CircleAlert, Eye, EyeOff, Link, Loader2, Repeat, Trash2 } from "@lucide/vue";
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
import { useAuthStore } from "@/stores/auth";
import { NETWORK_ERROR, toApiError, type ApiError } from "@/lib/apiError";
import { copyText, ticketUrl } from "@/lib/ticketLink";
import { COLUMN_CATEGORY_LABELS, type Board, type BoardPermission } from "@/services/boards";
import {
  TICKET_MAX_DESCRIPTION,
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
import TicketAttachments from "@/components/tickets/TicketAttachments.vue";
import TicketTimeline from "@/components/tickets/TicketTimeline.vue";
import { ATTACHMENT_MAX_BYTES, attachmentService } from "@/services/attachments";
import { labelService, pickLabelColor, type Label as BoardLabel } from "@/services/labels";

// Tiptap is most of the editor's weight: loaded when a panel first shows a description, not with the board.
const DescriptionEditor = defineAsyncComponent(() => import("@/components/tickets/DescriptionEditor.vue"));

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
  /** "Repeat": make a recurring template from this ticket, as saved. */
  repeat: [ticket: Ticket];
}>();

const toast = useAppToast();
const auth = useAuthStore();
const ticket = ref<Ticket | null>(null);
const loading = ref(false);
const draft = reactive<TicketFields>({ title: "", description: null, dueDate: null, priority: null });
/**
 * The description as last loaded or saved, in the editor's own HTML. The server's sanitized copy can
 * differ in spelling (attribute order), so "changed?" compares the editor's HTML with this, not with
 * the ticket. Typing never goes back into the editor; `editorRevision` does that on load and reload.
 */
const descriptionBase = ref<string | null>(null);
const editorRevision = ref(0);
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

/** `keepDescription`: leave the editor alone (a failed save mustn't throw away what was typed). */
function fill(from: Ticket, keepDescription = false) {
  ticket.value = from;
  loadedWithEdit = props.board.permissions.includes("TicketEdit");
  draft.title = committedTitle.value = from.title;
  draft.dueDate = from.dueDate;
  draft.priority = from.priority;
  if (!keepDescription) {
    draft.description = descriptionBase.value = from.description;
    editorRevision.value++;
  }
}

const saving = ref(false);
let saveAgain = false;

// Up here: the save status below reads it while the panel sets up.
const descriptionTooLong = computed(() => (draft.description?.length ?? 0) > TICKET_MAX_DESCRIPTION);

/**
 * The header's save status (#90), for changes made in this panel (not someone else's live update):
 * Saving while a field save, a status, assignee or label change runs or typed text waits for its second;
 * Not saved while a field change that failed to arrive is still in the fields (with Retry) or the
 * description is too long to send; otherwise the last outcome, Saved or Not saved.
 */
const outcome = ref<"idle" | "saved" | "failed">("idle");
/** A field save didn't arrive (offline, server error): Retry shows while its change is still unsaved. */
const fieldRetry = ref(false);
/** The description was typed and waits for its second before it is sent. */
const typing = ref(false);
/** A status, assignee or label change is running. */
const fieldAction = ref(false);
/** Fields with a committed change the server doesn't have yet (a title still being typed doesn't count). */
const unsaved = computed(() => {
  const current = ticket.value;
  return !!current && Object.values(changes(current, descriptionBase.value, fieldsToSave())).some(Boolean);
});
const retryable = computed(() => fieldRetry.value && unsaved.value);
const saveStatus = computed(() => {
  if (saving.value || typing.value || fieldAction.value) return "saving";
  if (retryable.value || (descriptionTooLong.value && editable.value)) return "failed";
  return outcome.value;
});
// The failed change was put back by hand: nothing is lost any more.
watch(unsaved, (now) => {
  if (!now && fieldRetry.value) {
    fieldRetry.value = false;
    outcome.value = "idle";
  }
});
/** Only for the ticket still shown: an answer for the one left behind doesn't speak for this one. */
function settle(current: Ticket, ok: boolean) {
  if (ticket.value?.id === current.id) outcome.value = ok ? "saved" : "failed";
}
/** A field save's outcome: like settle, and it decides whether Retry is offered. */
function settleFields(current: Ticket, ok: boolean, canRetry = false) {
  if (ticket.value?.id !== current.id) return;
  settle(current, ok);
  fieldRetry.value = canRetry;
}
function retry() {
  void save();
}
/** Settles when the running save (and whatever it queued) is done. */
let saveDone: Promise<void> = Promise.resolve();
let mergeRetries = 0;
/** The description's pending autosave (see onDescription). Declared up here: the ticket watcher reads it at once. */
let descriptionTimer: ReturnType<typeof setTimeout> | undefined;
/** TicketEdit on the board the shown ticket was loaded from: props.board may already be the next board. */
let loadedWithEdit = false;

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
    saveLeft();
    saveAgain = false;
    outcome.value = "idle";
    fieldRetry.value = false;
    if (number === null) {
      latest++;
      ticket.value = null; // closed: nothing left for a later saveLeft to send again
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
 * right after (with the new version). A stale version (someone else saved first) is merged when we
 * changed different fields, otherwise the ticket is reloaded.
 */
async function save() {
  if (!ticket.value || !editable.value || busy.value) return;
  if (saving.value) {
    saveAgain = true;
    return;
  }
  saving.value = true;
  let finished!: () => void;
  saveDone = new Promise((resolve) => (finished = resolve));
  try {
    do {
      saveAgain = false;
      await saveOnce();
    } while (saveAgain && editable.value && !busy.value);
  } finally {
    saving.value = false;
    finished();
  }
}


/** A description over the limit isn't sent (the server would refuse the whole save): the panel says so instead. */
function fieldsToSave(): TicketFields {
  return {
    title: committedTitle.value,
    description: descriptionTooLong.value ? descriptionBase.value : draft.description,
    dueDate: draft.dueDate || null,
    priority: draft.priority,
  };
}

/** Which fields `sent` changes compared with `base` (its description compared with `baseDescription`). */
function changes(base: Ticket, baseDescription: string | null, sent: TicketFields) {
  return {
    title: sent.title !== base.title,
    description: sent.description !== baseDescription,
    dueDate: sent.dueDate !== base.dueDate,
    priority: sent.priority !== base.priority,
  };
}

async function saveOnce() {
  const current = ticket.value;
  if (!current) return;
  const baseDescription = descriptionBase.value;
  const sent = fieldsToSave();
  if (!Object.values(changes(current, baseDescription, sent)).some(Boolean)) return;

  try {
    const updated = await ticketService.update(current.boardId, current.id, sent, current.version);
    mergeRetries = 0;
    // Only if the panel still shows this ticket; either way the queued save still runs.
    if (ticket.value?.id === current.id) {
      ticket.value = updated;
      if (committedTitle.value === sent.title) committedTitle.value = updated.title;
      if (draft.title.trim() === sent.title) draft.title = updated.title;
      if ((draft.dueDate || null) === sent.dueDate) draft.dueDate = updated.dueDate;
      if (draft.priority === sent.priority) draft.priority = updated.priority;
      descriptionBase.value = sent.description;
    }
    settleFields(current, true);
    emit("changed", updated);
  } catch (err) {
    const error = toApiError(err);
    if (error.code === "TICKET_CHANGED" && mergeRetries < 3 && (await merge(current, baseDescription, sent))) {
      mergeRetries++;
      saveAgain = true; // our changes again, on top of theirs
      return;
    }
    mergeRetries = 0;
    saveAgain = false;
    if (error.code === "TICKET_CHANGED") {
      toast.error("Someone else changed this ticket at the same time. It's reloaded: make your change again.");
      await reload(current);
      settleFields(current, false);
    } else if (error.status === 404) {
      toast.error("This ticket was deleted.");
      settleFields(current, false);
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else if (transient(error)) {
      // Offline or a server hiccup: the change stays in the fields for Retry (or the next save, or closing).
      toast.error(error.message);
      settleFields(current, false, true);
    } else {
      // Refused (an invalid value): sending it again won't help, so show what is saved.
      toast.error(error.message);
      if (ticket.value?.id === current.id) fill(ticket.value, true);
      settleFields(current, false);
    }
  }
}

/** No answer, a timeout, a server error or too many requests: worth trying again. Anything else isn't. */
const transient = (error: ApiError) =>
  error.code === NETWORK_ERROR || error.status === 408 || error.status === 429 || (error.status ?? 0) >= 500;

/**
 * Someone else saved first. When they changed other fields than we did (a teammate dragged the card,
 * set a due date), take theirs and keep ours: true, and the caller saves ours again on the new
 * version. When both changed the same field, false: the caller reloads.
 */
async function merge(current: Ticket, baseDescription: string | null, sent: TicketFields): Promise<boolean> {
  let fresh: Ticket;
  try {
    fresh = await ticketService.get(current.boardId, current.id);
  } catch {
    return false;
  }
  if (ticket.value?.id !== current.id) return false;
  const ours = changes(current, baseDescription, sent);
  const theirs = {
    title: fresh.title !== current.title,
    description: fresh.description !== current.description,
    dueDate: fresh.dueDate !== current.dueDate,
    priority: fresh.priority !== current.priority,
  };
  // Theirs also clashes with what we changed after sending (the draft moved on since).
  const since = changes(current, baseDescription, fieldsToSave());
  const keys = Object.keys(theirs) as (keyof typeof theirs)[];
  if (keys.some((k) => theirs[k] && (ours[k] || since[k]))) return false;

  ticket.value = fresh;
  if (theirs.title) draft.title = committedTitle.value = fresh.title;
  if (theirs.dueDate) draft.dueDate = fresh.dueDate;
  if (theirs.priority) draft.priority = fresh.priority;
  if (theirs.description) {
    draft.description = descriptionBase.value = fresh.description;
    editorRevision.value++;
  }
  emit("changed", fresh);
  return true;
}

const attachmentsSection = ref<InstanceType<typeof TicketAttachments> | null>(null);

/** An image pasted or dropped into the description: stored as an inline attachment, its address goes in the text. */
async function uploadImage(file: File): Promise<string | null> {
  const current = ticket.value;
  if (!current || !editable.value) return null;
  if (file.size > ATTACHMENT_MAX_BYTES) {
    toast.error(`${file.name} is larger than 25 MB.`);
    return null;
  }
  try {
    return (await attachmentService.upload(current.boardId, current.id, file, true)).url;
  } catch (err) {
    toast.error(`${file.name}: ${toApiError(err).message}`);
    return null;
  }
}

/** While typing, save a second after the last keystroke; leaving the editor saves at once. */
function onDescription(html: string | null) {
  draft.description = html;
  clearTimeout(descriptionTimer);
  typing.value = true;
  descriptionTimer = setTimeout(flushDescription, 1000);
}
function flushDescription() {
  clearTimeout(descriptionTimer);
  descriptionTimer = undefined;
  typing.value = false;
  void save();
}

/**
 * The panel moves to another ticket or closes with changes not yet saved (the description's second
 * hadn't passed, or a save was still running). Saves them for the ticket left behind, after a running
 * save, on top of whatever that ticket now is.
 */
function saveLeft() {
  clearTimeout(descriptionTimer);
  descriptionTimer = undefined;
  typing.value = false;
  const left = ticket.value;
  if (!left || left.isArchived || !loadedWithEdit) return;
  const snapshot = fieldsToSave();
  const changed = changes(left, descriptionBase.value, snapshot);
  if (!Object.values(changed).some(Boolean)) return;
  const running = saveDone;
  void (async () => {
    await running;
    try {
      const fresh = await ticketService.get(left.boardId, left.id);
      const fields: TicketFields = {
        title: changed.title ? snapshot.title : fresh.title,
        description: changed.description ? snapshot.description : fresh.description,
        dueDate: changed.dueDate ? snapshot.dueDate : fresh.dueDate,
        priority: changed.priority ? snapshot.priority : fresh.priority,
      };
      emit("changed", await ticketService.update(left.boardId, left.id, fields, fresh.version));
    } catch {
      toast.error(`Your last change to ${left.key} wasn't saved.`);
    }
  })();
}
onBeforeUnmount(saveLeft);

/**
 * Someone else changed the open ticket (a live update, #35). Their change shows at once in every field
 * you haven't touched; what you are typing stays. When you both changed the same field, nothing is taken
 * here: your save then meets their version and the usual conflict handling decides (merge or reload).
 */
async function remoteChanged(card: Ticket) {
  const current = ticket.value;
  if (!current || card.id !== current.id || card.version === current.version || saving.value || busy.value) return;
  let fresh: Ticket;
  try {
    fresh = await ticketService.get(current.boardId, current.id);
  } catch {
    return; // gone or not allowed: the board's own update says so
  }
  if (ticket.value !== current || saving.value || busy.value) return; // moved on meanwhile
  const local = fieldsToSave();
  const mine = { ...changes(current, descriptionBase.value, local), title: local.title !== current.title || draft.title !== current.title };
  const theirs = {
    title: fresh.title !== current.title,
    description: fresh.description !== current.description,
    dueDate: fresh.dueDate !== current.dueDate,
    priority: fresh.priority !== current.priority,
  };
  const keys = Object.keys(theirs) as (keyof typeof theirs)[];
  if (keys.some((k) => theirs[k] && mine[k])) return;
  ticket.value = fresh;
  if (theirs.title) draft.title = committedTitle.value = fresh.title;
  if (theirs.dueDate) draft.dueDate = fresh.dueDate;
  if (theirs.priority) draft.priority = fresh.priority;
  if (theirs.description) {
    draft.description = descriptionBase.value = fresh.description;
    editorRevision.value++;
  }
}

defineExpose({ remoteChanged });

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
  const columnId = String(value);
  // After a running save, like archive: the move changes the version that save is about to send.
  if (!ticket.value || !editable.value || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
  if (columnId === current.columnId) return;
  busy.value = true;
  fieldAction.value = true;
  try {
    const moved = await ticketService.move(current.boardId, current.id, columnId, null, null);
    if (ticket.value?.id === current.id) ticket.value = moved; // the fields haven't changed: keep the draft
    emit("changed", moved);
    settle(current, true);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    settle(current, false);
    if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else if (error.status === 409) {
      await reload(current); // archived meanwhile: show it as it is now (read-only)
    }
  } finally {
    busy.value = false;
    fieldAction.value = false;
  }
  // A title committed while the move ran was skipped (busy): save it now, with the version the move returned.
  void save();
}

/**
 * Actions that aren't field edits wait for a running save (the editor's blur starts one as the button is
 * clicked) instead of being ignored. False: the panel moved on or another action started meanwhile.
 */
async function settled(current: Ticket) {
  if (saving.value) await saveDone;
  return ticket.value?.id === current.id && !busy.value;
}

/** Hands the ticket as saved (after a running save) to the board, which opens the template form with it. */
async function onRepeat() {
  if (!ticket.value || busy.value || !(await settled(ticket.value))) return;
  emit("repeat", ticket.value);
}

/** Like a status change: not a field edit, so it waits for a running save and is never queued with one. */
async function onToggleAssignee(userId: string, assign: boolean) {
  if (!ticket.value || !editable.value || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
  busy.value = true;
  fieldAction.value = true;
  try {
    const updated = assign
      ? await ticketService.assign(current.boardId, current.id, userId)
      : await ticketService.unassign(current.boardId, current.id, userId);
    if (ticket.value?.id === current.id) ticket.value = updated; // the fields haven't changed: keep the draft
    emit("changed", updated);
    settle(current, true);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    settle(current, false);
    if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else if (error.status === 409) {
      await reload(current);
    }
  } finally {
    busy.value = false;
    fieldAction.value = false;
  }
  void save(); // a title committed meanwhile was skipped
}

/** Like assignees: waits for a running save, then saves a title committed meanwhile. */
async function onToggleLabel(labelId: string, add: boolean) {
  if (!ticket.value || !editable.value || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
  busy.value = true;
  fieldAction.value = true;
  try {
    const updated = add
      ? await ticketService.addLabel(current.boardId, current.id, labelId)
      : await ticketService.removeLabel(current.boardId, current.id, labelId);
    if (ticket.value?.id === current.id) ticket.value = updated;
    emit("changed", updated);
    settle(current, true);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    settle(current, false);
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
    fieldAction.value = false;
  }
  void save();
}

/**
 * "Create label" in the picker (#92): make it on the board with an unused colour, then put it on the
 * ticket it was typed on, as one action: the panel stays busy throughout, and the label goes on that
 * ticket even if another one is opened meanwhile. The board's list reloads, so the new label shows in
 * every picker and filter.
 */
async function onCreateLabel(name: string) {
  if (!ticket.value || !editable.value || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
  busy.value = true;
  fieldAction.value = true;
  let created = false;
  try {
    const label = await labelService.create(current.boardId, name, pickLabelColor(props.labels ?? []));
    created = true;
    emit("labelsStale");
    const updated = await ticketService.addLabel(current.boardId, current.id, label.id);
    if (ticket.value?.id === current.id) ticket.value = updated;
    emit("changed", updated);
    settle(current, true);
  } catch (err) {
    const error = toApiError(err);
    // LABEL_NAME_TAKEN: someone made it meanwhile; the reloaded list has it to pick.
    toast.error(created ? `Label ${name} was created but not added: ${error.message}` : error.message);
    if (!created) emit("labelsStale");
    settle(current, false);
    if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else if (created && error.status === 409) {
      await reload(current);
    }
  } finally {
    busy.value = false;
    fieldAction.value = false;
  }
  void save();
}

const watchers = computed(() => ticket.value?.watchers ?? []);
const watching = computed(() => watchers.value.some((w) => w.id === auth.user?.id));

/**
 * Watching isn't a change to the ticket (no new version): only the watcher list is taken from the answer.
 * Like assignees it waits for a running save and holds `busy`, so no other answer (read before or after
 * the watch) can land in between and show the old list. Archived tickets too.
 */
async function onToggleWatcher(userId: string, watch: boolean) {
  if (!ticket.value || !can("TicketWatch") || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
  busy.value = true;
  try {
    const updated = watch
      ? await ticketService.addWatcher(current.boardId, current.id, userId)
      : await ticketService.removeWatcher(current.boardId, current.id, userId);
    if (ticket.value?.id === current.id) ticket.value = { ...ticket.value, watchers: updated.watchers };
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    } else {
      // Someone left the board or changed the list meanwhile: show the server's list.
      try {
        const fresh = await ticketService.get(current.boardId, current.id);
        if (ticket.value?.id === current.id) ticket.value = { ...ticket.value, watchers: fresh.watchers };
      } catch {
        // The next action reports what is wrong.
      }
    }
  } finally {
    busy.value = false;
  }
  void save(); // a title committed meanwhile was skipped
}

/** A click on a toast (its Undo) is outside the panel, but mustn't close it. */
function keepOpenForToasts(event: Event) {
  if ((event.target as Element | null)?.closest?.("[data-sonner-toaster]")) event.preventDefault();
}

/** `undo`: this is the toast's Undo, so no second Undo, and a restore goes back to where it was. */
async function setArchived(archived: boolean, undo = false) {
  // After a running save: its answer, arriving last, would undo the archive on screen.
  if (!ticket.value || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
  busy.value = true;
  try {
    const updated = await sendArchived(current, archived, undo);
    if (ticket.value?.id === current.id) fill(updated);
    emit("changed", updated);
    if (undo) toast.success(undoneMessage(updated, archived));
    else toast.successWithUndo(archived ? `${updated.key} archived` : `${updated.key} restored`, () => void undoArchived(updated, !archived));
  } catch (err) {
    toast.error(toApiError(err).message);
  } finally {
    busy.value = false;
  }
}
/** Says it was undone, so it doesn't read like someone else's archive or restore. */
const undoneMessage = (t: Ticket, archived: boolean) =>
  archived ? `Restore undone: ${t.key} is archived again` : `Archive undone: ${t.key} is back where it was`;
const sendArchived = (t: Ticket, archived: boolean, inPlace: boolean) => archived
  ? ticketService.archive(t.boardId, t.id)
  : ticketService.restore(t.boardId, t.id, inPlace);

/**
 * The toast's Undo can come after the panel moved to another ticket or closed: then it goes straight
 * to the server. Done already (someone else restored it meanwhile) is a no-op there, not an error.
 */
async function undoArchived(target: Ticket, archived: boolean) {
  if (ticket.value?.id === target.id) {
    await until(busy).toBe(false); // another action on it still running: after it, not skipped
    if (ticket.value?.id === target.id) return setArchived(archived, true);
  }
  try {
    const updated = await sendArchived(target, archived, true);
    // The panel may show another board by now: its list mustn't get this board's ticket (live updates bring it there).
    if (props.board.id === updated.boardId) emit("changed", updated);
    toast.success(undoneMessage(updated, archived));
  } catch (err) {
    toast.error(toApiError(err).message);
  }
}

/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const confirmDelete = ref(false);
async function remove() {
  if (!ticket.value || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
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
/** "Copy link" (#93): the ticket's own address, to paste in a chat. Shows the address when copying isn't possible. */
async function copyLink() {
  const t = ticket.value;
  if (!t) return;
  const url = ticketUrl(props.board.prefix, t.number);
  if (await copyText(url)) toast.success(`Link to ${t.key} copied`);
  else toast.infoLong("Copy this link", url);
}
</script>

<template>
  <Sheet :open="number !== null" @update:open="(open) => !open && emit('close')">
    <SheetContent class="w-full gap-0 sm:max-w-lg" data-testid="ticket-panel" @interact-outside="keepOpenForToasts">
      <template v-if="ticket">
        <SheetHeader class="gap-1 border-b pr-12">
          <div class="flex items-center gap-2">
            <Badge variant="outline" class="font-mono" data-testid="ticket-key">{{ ticket.key }}</Badge>
            <Badge v-if="ticket.isArchived" variant="secondary">Archived</Badge>
            <span class="ml-1 flex items-center gap-1 text-xs text-muted-foreground" role="status" data-testid="save-status" :data-state="saveStatus">
              <template v-if="saveStatus === 'saving'"><Loader2 class="size-3.5 animate-spin" aria-hidden="true" />Saving…</template>
              <template v-else-if="saveStatus === 'saved'"><Check class="size-3.5" aria-hidden="true" />Saved</template>
              <template v-else-if="saveStatus === 'failed'">
                <span class="flex items-center gap-1 text-destructive"><CircleAlert class="size-3.5" aria-hidden="true" />Not saved</span>
                <Button v-if="retryable" variant="link" size="sm" class="h-auto p-0 text-xs" data-testid="save-retry" @click="retry">Retry</Button>
              </template>
            </span>
            <Button
              variant="ghost"
              size="sm"
              class="ml-auto h-7 px-2 text-xs text-muted-foreground"
              data-testid="copy-link"
              @click="copyLink"
            >
              <Link class="size-3.5" aria-hidden="true" /> Copy link
            </Button>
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
              <Select v-if="editable" :model-value="ticket.columnId" :disabled="busy" @update:model-value="onStatus">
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
                :disabled="busy"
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
                :disabled="busy"
                :can-create="can('LabelCreate')"
                @toggle="onToggleLabel"
                @create="onCreateLabel"
              >
                <Button variant="outline" size="sm" class="h-auto min-h-8 max-w-full justify-start py-1" data-testid="ticket-labels-button">
                  <LabelChips v-if="ticket.labels.length" :labels="ticket.labels" />
                  <span v-else>Add labels</span>
                </Button>
              </LabelMenu>
              <LabelChips v-else-if="ticket.labels.length" :labels="ticket.labels" />
              <span v-else class="text-muted-foreground">None</span>
            </dd>

            <dt class="text-muted-foreground">Watchers</dt>
            <dd class="flex min-w-0 items-center gap-2" data-testid="ticket-watchers">
              <template v-if="can('TicketWatch')">
                <AssigneeMenu
                  :assignees="watchers"
                  :options="assignable ?? []"
                  :disabled="busy"
                  label="Watchers"
                  empty-text="Nobody to add"
                  testid="watcher"
                  @toggle="onToggleWatcher"
                >
                  <Button variant="outline" size="sm" class="h-auto min-h-8 min-w-0 justify-start py-1" data-testid="ticket-watchers-button">
                    <AssigneeAvatars v-if="watchers.length" :assignees="watchers" :max="4" sr-prefix="Watched by" />
                    <span class="truncate">{{ watchers.length ? `${watchers.length} watching` : "Nobody" }}</span>
                  </Button>
                </AssigneeMenu>
                <Button
                  variant="ghost"
                  size="sm"
                  class="shrink-0"
                  :disabled="busy || !auth.user"
                  :aria-pressed="watching"
                  data-testid="ticket-watch-toggle"
                  @click="auth.user && onToggleWatcher(auth.user.id, !watching)"
                >
                  <component :is="watching ? EyeOff : Eye" class="size-4" />
                  {{ watching ? "Unwatch" : "Watch" }}
                </Button>
              </template>
              <span v-else class="truncate">{{ watchers.map((w) => w.displayName).join(", ") || "Nobody" }}</span>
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

          <section class="space-y-2" data-testid="ticket-description">
            <h3 class="text-sm text-muted-foreground">Description</h3>
            <DescriptionEditor
              v-if="editable || draft.description"
              :content="draft.description"
              :revision="editorRevision"
              :editable="editable"
              :upload-image="uploadImage"
              @update:content="onDescription"
              @blur="flushDescription"
              @files="(files) => attachmentsSection?.upload(files)"
            />
            <p v-else class="text-sm text-muted-foreground" data-testid="description-none">None</p>
            <p v-if="descriptionTooLong && editable" class="text-sm text-destructive" data-testid="description-too-long">
              Too long to save. Shorten the description; your other changes still save.
            </p>
          </section>

          <TicketAttachments
            ref="attachmentsSection"
            :board-id="ticket.boardId"
            :ticket-id="ticket.id"
            :editable="editable"
            @changed="refresh(ticket)"
          />

          <TicketTimeline
            :people="assignable ?? []"
            :board-id="ticket.boardId"
            :ticket-id="ticket.id"
            :can-comment="!ticket.isArchived && can('TicketComment')"
            :revision="`${ticket.version}:${ticket.updatedAt}`"
          />

          <p class="text-xs text-muted-foreground">{{ created }}</p>
        </div>

        <div class="flex flex-wrap items-center justify-end gap-2 border-t p-4">
          <Button
            v-if="!ticket.isArchived && can('RecurringManage')"
            variant="outline"
            size="sm"
            class="mr-auto"
            :disabled="busy"
            data-testid="ticket-repeat"
            @click="onRepeat"
          >
            <Repeat class="size-4" /> Repeat
          </Button>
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
