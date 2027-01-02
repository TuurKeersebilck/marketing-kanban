<script setup lang="ts">
import { computed, onBeforeUnmount, reactive, ref, watch } from "vue";
import { until } from "@vueuse/core";
import {
  Archive,
  ArchiveRestore,
  CalendarDays,
  Check,
  ChevronDown,
  ChevronsUp,
  ChevronUp,
  CircleAlert,
  CopyPlus,
  Eye,
  Flag,
  Link,
  Loader2,
  Maximize2,
  Minimize2,
  OctagonAlert,
  Repeat,
  Tag,
  Trash2,
  UserPlus,
  UserRound,
  Users,
  X,
} from "@lucide/vue";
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
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Sheet, SheetClose, SheetContent, SheetDescription, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { useAppToast } from "@/composables/useAppToast";
import { oneLine, useGrowingText } from "@/composables/useGrowingText";
import { useTicketPanelSize } from "@/composables/useTicketPanelSize";
import { useAuthStore } from "@/stores/auth";
import { RESTORABLE } from "@/lib/deletions";
import { NETWORK_ERROR, toApiError, type ApiError } from "@/lib/apiError";
import { selectValueClass, valueClass } from "@/lib/propertyClasses";
import { fieldIcon } from "@/lib/ticketFields";
import { copyText, ticketKey, ticketUrl } from "@/lib/ticketLink";
import { COLUMN_CATEGORY_LABELS, type Board, type BoardPermission } from "@/services/boards";
import {
  TICKET_MAX_DESCRIPTION,
  TICKET_MAX_TITLE,
  TICKET_PRIORITIES,
  ticketService,
  type Assignee,
  type Ticket,
  type TicketFields,
  type TicketPriority,
  type UserRef,
} from "@/services/tickets";
import BoardMark from "@/components/common/BoardMark.vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import { dueState } from "@/lib/dueDates";
import AddToCalendarMenu from "@/components/tickets/AddToCalendarMenu.vue";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import AssigneeMenu from "@/components/tickets/AssigneeMenu.vue";
import CustomFieldValue from "@/components/tickets/CustomFieldValue.vue";
import LabelChips from "@/components/tickets/LabelChips.vue";
import DayInput from "@/components/tickets/DayInput.vue";
import LabelMenu from "@/components/tickets/LabelMenu.vue";
import ReporterMenu from "@/components/tickets/ReporterMenu.vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import TicketAttachments from "@/components/tickets/TicketAttachments.vue";
import TicketTimeline from "@/components/tickets/TicketTimeline.vue";
import { ATTACHMENT_MAX_BYTES, attachmentService } from "@/services/attachments";
import { descriptionTemplateService, type DescriptionTemplate } from "@/services/descriptionTemplates";
import { labelService, pickLabelColor, type Label as BoardLabel } from "@/services/labels";
import { lazyComponent } from "@/lib/lazyComponent";

// Tiptap is most of the editor's weight: loaded when a panel first shows a description, not with the board.
const DescriptionEditor = lazyComponent(() => import("@/components/tickets/DescriptionEditor.vue"));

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
  /** "Duplicate" made this copy of the ticket (as it was then). */
  duplicated: [original: Ticket, copy: Ticket];
  /** "Repeat": make a recurring template from this ticket, as saved. */
  repeat: [ticket: Ticket];
}>();

const toast = useAppToast();
const auth = useAuthStore();
const { fullScreen } = useTicketPanelSize();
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
/** The status as name and, apart, its meaning ("Approval", "Done"): the meaning is shown quieter. */
function statusParts(c: Board["columns"][number] | undefined) {
  const full = statusOf(c);
  const at = full.lastIndexOf(" · ");
  return at < 0 ? { name: full, meaning: "" } : { name: full.slice(0, at), meaning: full.slice(at + 3) };
}
const statusShown = computed(() => statusParts(column.value));

/** Hidden fields this ticket shows anyway, after a click on the link under the others. */
const revealed = ref<string[]>([]);
const shownFields = computed(() => props.board.fields.filter((f) => !f.isHidden || revealed.value.includes(f.key)));
/** Hidden for the board, but filled in here. A reporter who also created the ticket adds nothing to "Created by". */
const hiddenFields = computed(() => props.board.fields.filter((f) => f.isHidden && hasValue(f.key)));
/** Not opened yet, also when it got its value (or was hidden) after the click. */
const stillHidden = computed(() => hiddenFields.value.filter((f) => !revealed.value.includes(f.key)));
const opened = computed(() => props.board.fields.some((f) => f.isHidden && revealed.value.includes(f.key)));
const hasProperties = computed(() => shownFields.value.length > 0 || stillHidden.value.length > 0);
function toggleHidden() {
  revealed.value = stillHidden.value.length ? [...revealed.value, ...stillHidden.value.map((f) => f.key)] : [];
}
function hasValue(key: string) {
  const t = ticket.value;
  if (!t) return false;
  switch (key) {
    case "assignees": return t.assignees.length > 0;
    case "reporter": return !!t.reporter && t.reporter.id !== t.createdBy.id;
    case "labels": return t.labels.length > 0;
    case "dueDate": return !!draft.dueDate;
    case "priority": return !!draft.priority;
    default: return valueOf(key) !== null;
  }
}

/** Overdue or due soon, as on the card: said in words next to the date (never colour alone). */
const due = computed(() => dueState(draft.dueDate, column.value?.category === "Done", auth.user?.workspaceTimeZone));
/** "Add to calendar": the ticket as saved, never a date or title still on its way. */
const calendarEvent = computed(() => {
  const t = ticket.value;
  return t?.dueDate
    ? { ticketId: t.id, title: `${t.key} ${t.title}`, url: ticketUrl(props.board.prefix, t.number), date: t.dueDate }
    : null;
});

/** The same icons and colours as TicketPriorityIcon on the cards, at the size of a property value. */
const PRIORITY_ICON: Record<TicketPriority, { icon: typeof Flag; class: string }> = {
  Urgent: { icon: OctagonAlert, class: "text-red-600 dark:text-red-400" },
  High: { icon: ChevronsUp, class: "text-orange-600 dark:text-orange-400" },
  Medium: { icon: ChevronUp, class: "text-amber-600 dark:text-amber-400" },
  Low: { icon: ChevronDown, class: "text-sky-600 dark:text-sky-400" },
};

/**
 * The title is a textarea that grows with its text, so a long title wraps like a heading instead of
 * scrolling sideways. It stays one line of text: Enter commits (as before) and pasted line breaks become spaces.
 */
const titleField = ref<HTMLTextAreaElement | null>(null);
useGrowingText(titleField, () => draft.title);
function onTitleInput(event: Event) {
  draft.title = oneLine((event.target as HTMLTextAreaElement).value);
}

/** `keepDescription`: leave the editor alone (a failed save mustn't throw away what was typed). */
function fill(from: Ticket, keepDescription = false) {
  ticket.value = from;
  if (!editable.value) pending.value = {}; // read-only (now): show what the server has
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

/**
 * Values of the board's own fields (#197) the server doesn't have yet, by field id. They go through the same save queue as
 * the title and due date, one request each: the server keeps them apart, so nobody else's change is in the way.
 */
const pending = ref<Record<string, string | null>>({});
const valueOf = (fieldId: string) =>
  fieldId in pending.value ? pending.value[fieldId]! : (ticket.value?.fields?.find((f) => f.fieldId === fieldId)?.value ?? null);
function onField(fieldId: string, value: string | null, now = true) {
  pending.value[fieldId] = value;
  if (now) void save();
  else saveSoon();
}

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
  return !!current && (Object.keys(pending.value).length > 0 || Object.values(changes(current, descriptionBase.value, fieldsToSave())).some(Boolean));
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
  if (ticket.value?.id !== current.id) return;
  if (!ok) runFailed = true;
  outcome.value = ok && !runFailed ? "saved" : "failed";
}
/** One of the changes sent together was refused: the ones after it don't make that "Saved". */
let runFailed = false;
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
/** The pending autosave of what is being typed (see saveSoon). Declared up here: the ticket watcher reads it at once. */
let typingTimer: ReturnType<typeof setTimeout> | undefined;
/** TicketEdit on the board the shown ticket was loaded from: props.board may already be the next board. */
let loadedWithEdit = false;

/**
 * The board's description templates (#192), read only when this ticket has an empty description to start. When that fails
 * the description is just empty, as without them. Declared up here: the ticket watcher below runs at once.
 */
const templates = ref<DescriptionTemplate[]>([]);
let templatesFor: string | undefined;
watch(() => (editable.value && draft.description === null ? ticket.value?.id : undefined), async (ticketId) => {
  if (!ticketId || !ticket.value || templatesFor === ticketId) return;
  templatesFor = ticketId;
  templates.value = [];
  try {
    const loaded = await descriptionTemplateService.list(ticket.value.boardId);
    if (templatesFor === ticketId) templates.value = loaded;
  } catch {
    if (templatesFor === ticketId) templatesFor = undefined;
  }
});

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
    if (error.code === "TICKET_DELETED") toast.info(`${ticketKey(props.board.prefix, number)} was deleted.`, RESTORABLE);
    else toast.error(error.status === 404 ? "Ticket not found." : error.message);
    emit("close", true);
  } finally {
    if (request === latest) loading.value = false;
  }
}

const descriptionEditor = ref<{ finish: () => void } | null>(null);

// The board too: the view is reused between boards, and MKT-1 and HR-1 share the number 1.
watch(
  [() => props.board.id, () => props.number],
  ([boardId, number]) => {
    saveLeft();
    pending.value = {};
    saveAgain = false;
    outcome.value = "idle";
    fieldRetry.value = false;
    revealed.value = [];
    templatesFor = undefined; // read again: they may have changed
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
 * The same board, read again: someone changed its fields, labels, columns or members, or the live connection was away for
 * a while. The ticket may have changed with it. Whatever is being typed or waits to be saved stays.
 */
watch(() => props.board, async (board, before) => {
  if (board.id !== before.id || !ticket.value) return;
  const couldEdit = loadedWithEdit;
  loadedWithEdit = board.permissions.includes("TicketEdit"); // may have changed with it: saveLeft goes by this
  if (!(await settled(ticket.value))) return; // an action still running brings the ticket itself
  const current = ticket.value;
  let fresh: Ticket;
  try {
    fresh = await ticketService.get(current.boardId, current.id);
  } catch (err) {
    if (toApiError(err).status !== 404 || ticket.value?.id !== current.id) return; // the next action reports what is wrong
    toast.error("Ticket not found."); // deleted while the connection was away
    emit("removed", current.id);
    emit("close", true);
    return;
  }
  if (ticket.value !== current || saving.value || busy.value) return; // changed here meanwhile: that answer is newer
  emit("changed", fresh);
  if (couldEdit && !editable.value) fill(fresh); // only reading from now on: nothing of ours is left to keep
  else take(fresh);
});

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
  runFailed = false;
  let finished!: () => void;
  saveDone = new Promise((resolve) => (finished = resolve));
  try {
    do {
      saveAgain = false;
      if (await saveOnce()) await saveCustomFields();
    } while (saveAgain && editable.value && !busy.value);
  } finally {
    saving.value = false;
    runFailed = false;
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

type Changed = ReturnType<typeof changes>;
/** Which fields differ between two answers of the server. */
const between = (a: Ticket, b: Ticket): Changed => ({
  title: a.title !== b.title,
  description: a.description !== b.description,
  dueDate: a.dueDate !== b.dueDate,
  priority: a.priority !== b.priority,
});
/** Shows `fresh`, with the fields someone else changed. False, and nothing taken, when `mine` has one of those too. */
function takeTheirs(current: Ticket, fresh: Ticket, mine: Changed): boolean {
  const theirs = between(current, fresh);
  if ((Object.keys(theirs) as (keyof Changed)[]).some((k) => theirs[k] && mine[k])) return false;
  ticket.value = fresh;
  if (theirs.title) draft.title = committedTitle.value = fresh.title;
  if (theirs.dueDate) draft.dueDate = fresh.dueDate;
  if (theirs.priority) draft.priority = fresh.priority;
  if (theirs.description) {
    draft.description = descriptionBase.value = fresh.description;
    editorRevision.value++;
  }
  return true;
}
/** What the user changed and the server doesn't have, a half-typed title included. */
function unsavedFields(current: Ticket): Changed {
  const local = fieldsToSave();
  return { ...changes(current, descriptionBase.value, local), title: local.title !== current.title || draft.title !== current.title };
}
/**
 * The ticket as an action that isn't a field edit (a status, a label, a custom field) returned it. It can carry a field
 * someone else changed just before: that shows too, or our next save would put the old one back. When we changed that
 * field as well, the old version stays, so our save meets theirs and the usual conflict handling decides.
 */
function take(updated: Ticket) {
  const current = ticket.value;
  if (current?.id !== updated.id || takeTheirs(current, updated, unsavedFields(current))) return;
  const { title, description, dueDate, priority, version } = current;
  ticket.value = { ...updated, title, description, dueDate, priority, version };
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

/** False: no use sending the custom fields after it now (offline, or the ticket is gone). */
async function saveOnce(): Promise<boolean> {
  const current = ticket.value;
  if (!current) return false;
  const baseDescription = descriptionBase.value;
  const sent = fieldsToSave();
  if (!Object.values(changes(current, baseDescription, sent)).some(Boolean)) return true;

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
      return true;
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
      return false;
    } else if (transient(error)) {
      // Offline or a server hiccup: the change stays in the fields for Retry (or the next save, or closing).
      toast.error(error.message);
      settleFields(current, false, true);
      return false;
    } else {
      // Refused (an invalid value): sending it again won't help, so show what is saved.
      toast.error(error.message);
      if (ticket.value?.id === current.id) fill(ticket.value, true);
      settleFields(current, false);
    }
  }
  return true;
}

async function saveCustomFields() {
  const current = ticket.value;
  if (!current) return;
  const mine = pending.value; // another ticket gets its own; what is left in here then goes with saveLeft
  for (const fieldId of Object.keys(mine)) {
    const value = mine[fieldId]!;
    const drop = () => {
      if (mine[fieldId] === value) delete mine[fieldId]; // unless it changed again meanwhile
    };
    try {
      const updated = await ticketService.setField(current.boardId, current.id, fieldId, value);
      drop();
      take(updated);
      if (ticket.value?.id === current.id && !unsaved.value) fieldRetry.value = false; // a Retry that worked
      settle(current, true);
      emit("changed", updated);
    } catch (err) {
      const error = toApiError(err);
      toast.error(error.message);
      if (transient(error)) {
        saveAgain = false;
        settleFields(current, false, true); // stays for Retry
        return;
      }
      drop();
      settle(current, false);
      if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
        emit("removed", current.id);
        if (ticket.value?.id === current.id) emit("close");
        return;
      }
      if (error.status === 409) await reload(current); // archived meanwhile: read-only now
      else await refresh(current); // the field or option was deleted
    }
    if (ticket.value?.id !== current.id) return;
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
  // Theirs also clashes with what we changed after sending (the draft moved on since).
  const since = changes(current, baseDescription, fieldsToSave());
  const mine = { title: ours.title || since.title, description: ours.description || since.description, dueDate: ours.dueDate || since.dueDate, priority: ours.priority || since.priority };
  if (!takeTheirs(current, fresh, mine)) return false;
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

/** While typing (the description, a date), save a second after the last keystroke; leaving the field saves at once. */
function onDescription(html: string | null) {
  draft.description = html;
  saveSoon();
}
function saveSoon() {
  clearTimeout(typingTimer);
  typing.value = true;
  typingTimer = setTimeout(flush, 1000);
}
function flushTyped() {
  if (typing.value) flush();
}
function flush() {
  clearTimeout(typingTimer);
  typingTimer = undefined;
  typing.value = false;
  void save();
}

/**
 * The panel moves to another ticket or closes with changes not yet saved (the description's second
 * hadn't passed, or a save was still running). Saves them for the ticket left behind, after a running
 * save, on top of whatever that ticket now is.
 */
function saveLeft() {
  // One of the board's own fields still being typed in: leaving it hands over what is there.
  const typingIn = document.activeElement;
  if (typingIn instanceof HTMLElement && typingIn.closest("[data-custom-field]")) typingIn.blur();
  // The same for an address typed last in the description: the browser's Back leaves the cursor in it.
  descriptionEditor.value?.finish();
  clearTimeout(typingTimer);
  typingTimer = undefined;
  typing.value = false;
  const left = ticket.value;
  if (!left || left.isArchived || !loadedWithEdit) return;
  const snapshot = fieldsToSave();
  const changed = changes(left, descriptionBase.value, snapshot);
  const fieldsChanged = Object.values(changed).some(Boolean);
  const custom = pending.value;
  if (!fieldsChanged && !Object.keys(custom).length) return;
  const running = saveDone;
  void (async () => {
    await running;
    // Each on its own: one the server refuses doesn't take the others with it.
    const sends: (() => Promise<Ticket>)[] = [];
    if (fieldsChanged)
      sends.push(async () => {
        const fresh = await ticketService.get(left.boardId, left.id);
        const fields: TicketFields = {
          title: changed.title ? snapshot.title : fresh.title,
          description: changed.description ? snapshot.description : fresh.description,
          dueDate: changed.dueDate ? snapshot.dueDate : fresh.dueDate,
          priority: changed.priority ? snapshot.priority : fresh.priority,
        };
        return ticketService.update(left.boardId, left.id, fields, fresh.version);
      });
    // What the running save got through is gone from here already.
    for (const [fieldId, value] of Object.entries(custom))
      sends.push(() => ticketService.setField(left.boardId, left.id, fieldId, value));
    let failed = 0;
    for (const send of sends) {
      try {
        emit("changed", await send());
      } catch {
        failed++;
      }
    }
    if (failed) toast.error(failed === 1 ? `Your last change to ${left.key} wasn't saved.` : `Your last ${failed} changes to ${left.key} weren't saved.`);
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
  takeTheirs(current, fresh, unsavedFields(current));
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
    take(fresh);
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

function onDueDate(value: string | null, now = true) {
  draft.dueDate = value;
  if (now) void save();
  else saveSoon();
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
    take(moved);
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

/** From the click on, not only while it is sent (`busy`): two clicks during a save would both wait for it, and make two copies. */
const duplicating = ref(false);
async function onDuplicate() {
  if (duplicating.value) return;
  duplicating.value = true;
  try {
    await duplicate();
  } finally {
    duplicating.value = false;
  }
}
/** The panel stays on this ticket: the board shows the copy, and its message opens it. */
async function duplicate() {
  if (!ticket.value || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
  if (descriptionTooLong.value && editable.value) {
    toast.error("The description is too long to save. Shorten it first, or the copy won't have your last changes.");
    return;
  }
  if (unsaved.value) {
    // Something that didn't arrive before (Retry): the copy would miss it. When it fails again, that says why.
    await save();
    if (ticket.value?.id !== current.id || unsaved.value || busy.value) return;
  }
  busy.value = true;
  try {
    emit("duplicated", current, await ticketService.duplicate(current.boardId, current.id));
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404 && error.code === "TICKET_NOT_FOUND") {
      emit("removed", current.id);
      if (ticket.value?.id === current.id) emit("close");
    }
  } finally {
    busy.value = false;
  }
  void save(); // what was changed meanwhile was skipped
}

const onToggleAssignee = (userId: string, assign: boolean) =>
  changePeople((t) => (assign ? ticketService.assign(t.boardId, t.id, userId) : ticketService.unassign(t.boardId, t.id, userId)));
const onReporter = (userId: string) => changePeople((t) => ticketService.setReporter(t.boardId, t.id, userId));

/** Like a status change: not a field edit, so it waits for a running save and is never queued with one. */
async function changePeople(send: (current: Ticket) => Promise<Ticket>) {
  if (!ticket.value || !editable.value || busy.value || !(await settled(ticket.value))) return;
  const current = ticket.value;
  busy.value = true;
  fieldAction.value = true;
  try {
    const updated = await send(current);
    take(updated);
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
    take(updated);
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
    take(updated);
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
const personName = (p: Assignee) => (p.isDisabled ? `${p.displayName} (disabled)` : p.displayName);
const watcherNames = computed(() => watchers.value.map(personName).join(", "));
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
  if (archived && unsaved.value) {
    // Something that didn't arrive before (Retry): archived it can't be saved any more. When it fails again, that says why.
    await save();
    if (ticket.value?.id !== current.id || unsaved.value || busy.value) return;
  }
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
    <SheetContent
      :class="['w-full gap-0 sm:max-w-none', fullScreen ? 'border-l-0' : 'sm:w-[max(36rem,66.667vw)]']"
      :data-size="fullScreen ? 'full' : 'wide'"
      :show-close="false"
      data-testid="ticket-panel"
      @interact-outside="keepOpenForToasts"
    >
      <template v-if="ticket">
        <!-- The bar stays put while the ticket scrolls: where it lives, whether it saved, and the way out. -->
        <div class="flex h-14 shrink-0 items-center gap-2 border-b pr-2 pl-4 sm:pl-6">
          <div class="flex min-w-0 items-center gap-2 text-sm">
            <BoardMark :prefix="board.prefix" class="size-5 rounded-[5px] text-[9px] max-sm:hidden" />
            <span class="truncate text-muted-foreground max-sm:hidden">{{ board.name }}</span>
            <span class="text-muted-foreground/60 max-sm:hidden" aria-hidden="true">/</span>
            <span class="shrink-0 font-mono text-[13px] font-medium tracking-tight" data-testid="ticket-key">{{ ticket.key }}</span>
          </div>
          <span class="ml-1 flex min-w-0 items-center gap-1 text-xs text-muted-foreground" role="status" data-testid="save-status" :data-state="saveStatus">
            <template v-if="saveStatus === 'saving'"><Loader2 class="size-3.5 animate-spin" aria-hidden="true" />Saving…</template>
            <template v-else-if="saveStatus === 'saved'"><Check class="size-3.5" aria-hidden="true" />Saved</template>
            <template v-else-if="saveStatus === 'failed'">
              <span class="flex items-center gap-1 whitespace-nowrap text-destructive"><CircleAlert class="size-3.5" aria-hidden="true" /><span :class="retryable && 'max-sm:sr-only'">Not saved</span></span>
              <Button v-if="retryable" variant="link" size="sm" class="h-auto p-0 text-xs" data-testid="save-retry" @click="retry">Retry</Button>
            </template>
          </span>
          <div class="ml-auto flex shrink-0 items-center gap-0.5">
            <!-- Watchers (#195): the eye is for yourself, the faces open the list with everyone. -->
            <div class="flex items-center" role="group" aria-label="Watchers" data-testid="ticket-watchers">
              <Button
                v-if="can('TicketWatch')"
                variant="ghost"
                size="icon"
                :class="[
                  'size-8 max-sm:size-10',
                  watching
                    ? 'bg-highlight/60 text-highlight-foreground hover:bg-highlight/70 hover:text-highlight-foreground dark:bg-highlight/15 dark:text-highlight dark:hover:bg-highlight/25 dark:hover:text-highlight'
                    : 'text-muted-foreground hover:text-foreground',
                ]"
                :disabled="busy || !auth.user"
                aria-label="Watch this ticket"
                :aria-pressed="watching"
                :title="watching ? 'You watch this ticket. Click to stop' : 'Watch this ticket'"
                data-testid="ticket-watch-toggle"
                @click="auth.user && onToggleWatcher(auth.user.id, !watching)"
              >
                <Eye class="size-4" aria-hidden="true" />
              </Button>
              <Eye v-else class="mx-1.5 size-4 text-muted-foreground" aria-hidden="true" />
              <AssigneeMenu
                v-if="can('TicketWatch') || watchers.length"
                :readonly="!can('TicketWatch')"
                :assignees="watchers"
                :options="assignable ?? []"
                :disabled="busy"
                label="Watchers"
                empty-text="Nobody to add"
                testid="watcher"
                @toggle="onToggleWatcher"
              >
                <Button
                  variant="ghost"
                  size="sm"
                  class="h-8 px-1.5 text-muted-foreground hover:text-foreground max-sm:h-10 max-sm:min-w-9"
                  :aria-label="watchers.length ? `Watchers: ${watcherNames}` : 'Add watchers'"
                  :title="watchers.length ? undefined : 'Add watchers'"
                  data-testid="ticket-watchers-button"
                >
                  <template v-if="watchers.length">
                    <AssigneeAvatars class="max-sm:hidden" :assignees="watchers" :max="4" sr-prefix="Watched by" />
                    <span class="text-sm tabular-nums sm:hidden" aria-hidden="true">{{ watchers.length }}</span>
                  </template>
                  <UserPlus v-else class="size-4" aria-hidden="true" />
                </Button>
              </AssigneeMenu>
              <span v-else class="px-1.5 text-sm text-muted-foreground"><span aria-hidden="true">0</span><span class="sr-only">Nobody watches this ticket</span></span>
            </div>
            <Button
              variant="ghost"
              size="sm"
              class="text-muted-foreground hover:text-foreground max-sm:size-10 max-sm:px-0"
              aria-label="Copy link"
              title="Copy link"
              data-testid="copy-link"
              @click="copyLink"
            >
              <Link class="size-4" aria-hidden="true" /><span class="max-sm:hidden" aria-hidden="true">Copy link</span>
            </Button>
            <Button
              variant="ghost"
              size="icon"
              class="size-8 text-muted-foreground hover:text-foreground max-sm:hidden"
              :aria-label="fullScreen ? 'Make the ticket smaller' : 'Show the ticket full screen'"
              :title="fullScreen ? 'Make smaller' : 'Full screen'"
              data-testid="panel-size"
              @click="fullScreen = !fullScreen"
            >
              <component :is="fullScreen ? Minimize2 : Maximize2" class="size-4" aria-hidden="true" />
            </Button>
            <SheetClose as-child>
              <Button variant="ghost" size="icon" class="size-8 text-muted-foreground hover:text-foreground max-sm:size-10">
                <X class="size-4.5" aria-hidden="true" />
                <span class="sr-only">Close</span>
              </Button>
            </SheetClose>
          </div>
        </div>

        <!--
          The panel's own width decides the layout, not the window's: from 64rem the properties sit in a column on
          the right (below that they would leave the description too narrow). Lines never get wider than is easy to read.
        -->
        <div class="@container flex-1 overflow-y-auto overscroll-contain">
          <div
            class="mx-auto flex max-w-3xl flex-col gap-8 px-4 pt-5 pb-8 sm:px-6 sm:pt-6"
            :class="hasProperties && '@5xl:grid @5xl:max-w-6xl @5xl:grid-cols-[minmax(0,1fr)_20rem] @5xl:gap-x-10'"
          >
            <header class="flex flex-col gap-3 @5xl:col-span-2">
              <SheetTitle class="sr-only">{{ ticket.key }} {{ ticket.title }}</SheetTitle>
              <SheetDescription class="sr-only">Ticket details. Changes save by themselves.</SheetDescription>
              <textarea
                ref="titleField"
                :value="draft.title"
                rows="1"
                :maxlength="TICKET_MAX_TITLE"
                :readonly="!editable"
                aria-label="Title"
                class="-mx-2 block w-[calc(100%+1rem)] resize-none overflow-hidden rounded-lg border border-transparent bg-transparent px-2 py-1 font-display text-[1.375rem] leading-tight font-semibold tracking-[-0.015em] text-foreground transition-colors outline-none sm:text-2xl"
                :class="editable && 'hover:bg-accent/70 focus-visible:border-ring focus-visible:bg-card focus-visible:ring-3 focus-visible:ring-ring/80 dark:hover:bg-accent/50'"
                data-testid="ticket-title"
                @input="onTitleInput"
                @blur="onTitleBlur"
                @keydown.enter="onTitleEnter"
              />
              <div class="flex flex-wrap items-center gap-2">
                <Select v-if="editable" :model-value="ticket.columnId" :disabled="busy" @update:model-value="onStatus">
                  <SelectTrigger
                    size="sm"
                    class="h-8 rounded-full border-border bg-card pr-2.5 pl-2 font-medium shadow-card hover:bg-accent dark:bg-card dark:hover:bg-accent"
                    aria-label="Status"
                    data-testid="ticket-status-select"
                  >
                    <SelectValue>
                      <StatusGlyph v-if="column" :category="column.category" class="size-4" />
                      <span>{{ statusShown.name }}</span>
                      <span v-if="statusShown.meaning" class="font-normal text-muted-foreground">{{ statusShown.meaning }}</span>
                    </SelectValue>
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem v-for="c in board.columns" :key="c.id" :value="c.id">
                      <StatusGlyph :category="c.category" />{{ statusOf(c) }}
                    </SelectItem>
                  </SelectContent>
                </Select>
                <span
                  v-else
                  class="flex h-8 items-center gap-2 rounded-full border bg-card px-2.5 text-sm font-medium"
                  data-testid="ticket-status"
                >
                  <StatusGlyph v-if="column" :category="column.category" class="size-4" />
                  {{ statusShown.name }}
                  <span v-if="statusShown.meaning" class="font-normal text-muted-foreground">{{ statusShown.meaning }}</span>
                </span>
                <Badge v-if="ticket.isArchived" variant="secondary" class="h-8 rounded-full px-3 text-[13px]">
                  <Archive class="size-3.5" aria-hidden="true" /> Archived
                </Badge>
              </div>
            </header>

            <!-- Properties, in the board's own order (#196): values read as text, and show they can be changed on hover and focus. -->
            <div v-if="hasProperties" class="@5xl:col-start-2 @5xl:row-start-2 @5xl:self-start">
              <dl class="grid grid-cols-[6.75rem_minmax(0,1fr)] items-start gap-x-3 gap-y-1 text-sm sm:grid-cols-[8rem_minmax(0,1fr)] @5xl:grid-cols-[6.75rem_minmax(0,1fr)]" data-testid="ticket-properties">
                <template v-for="field in shownFields" :key="field.key">
                  <template v-if="field.key === 'assignees'">
                    <dt class="flex h-9 items-center gap-2 text-muted-foreground">
                      <Users class="size-4 opacity-70" aria-hidden="true" />Assignees
                    </dt>
                    <dd class="flex min-h-9 min-w-0 items-center gap-2" data-testid="ticket-assignees">
                      <AssigneeMenu
                        v-if="editable"
                        :assignees="ticket.assignees"
                        :options="assignable ?? []"
                        :disabled="busy"
                        @toggle="onToggleAssignee"
                      >
                        <Button variant="ghost" size="sm" :class="valueClass" data-testid="ticket-assignees-button">
                          <AssigneeAvatars v-if="ticket.assignees.length" :assignees="ticket.assignees" :max="5" />
                          <span v-if="ticket.assignees.length" class="truncate">{{ ticket.assignees.map((a) => a.displayName).join(", ") }}</span>
                          <span v-else class="text-muted-foreground">Assign</span>
                        </Button>
                      </AssigneeMenu>
                      <span v-else class="truncate">
                        {{ ticket.assignees.map(personName).join(", ") || "Nobody" }}
                      </span>
                    </dd>
                  </template>
                  <template v-else-if="field.key === 'reporter' && ticket.reporter">
                    <dt class="flex h-9 items-center gap-2 text-muted-foreground">
                      <UserRound class="size-4 opacity-70" aria-hidden="true" />Reporter
                    </dt>
                    <dd class="flex min-h-9 min-w-0 items-center gap-2" data-testid="ticket-reporter">
                      <ReporterMenu v-if="editable" :reporter="ticket.reporter" :options="assignable ?? []" :disabled="busy" @select="onReporter">
                        <Button
                          variant="ghost"
                          size="sm"
                          :class="valueClass"
                          :aria-label="`Reporter: ${personName(ticket.reporter)}`"
                          data-testid="ticket-reporter-button"
                        >
                          <UserAvatar :name="ticket.reporter.displayName" :url="ticket.reporter.avatarUrl" aria-hidden="true" />
                          <span class="truncate">{{ personName(ticket.reporter) }}</span>
                        </Button>
                      </ReporterMenu>
                      <span v-else class="truncate">{{ personName(ticket.reporter) }}</span>
                    </dd>
                  </template>
                  <template v-else-if="field.key === 'labels'">
                    <dt class="flex h-9 items-center gap-2 text-muted-foreground">
                      <Tag class="size-4 opacity-70" aria-hidden="true" />Labels
                    </dt>
                    <dd class="flex min-h-9 min-w-0 items-center" data-testid="ticket-labels">
                      <LabelMenu
                        v-if="editable"
                        :selected="ticket.labels"
                        :options="labels ?? []"
                        :disabled="busy"
                        :can-create="can('LabelCreate')"
                        @toggle="onToggleLabel"
                        @create="onCreateLabel"
                      >
                        <Button variant="ghost" size="sm" :class="valueClass" data-testid="ticket-labels-button">
                          <LabelChips v-if="ticket.labels.length" :labels="ticket.labels" />
                          <span v-else class="text-muted-foreground">Add labels</span>
                        </Button>
                      </LabelMenu>
                      <LabelChips v-else-if="ticket.labels.length" :labels="ticket.labels" />
                      <span v-else class="text-muted-foreground">None</span>
                    </dd>
                  </template>
                  <template v-else-if="field.key === 'dueDate'">
                    <dt class="flex h-9 items-center">
                      <Label for="ticket-due" class="gap-2 font-normal text-muted-foreground">
                        <CalendarDays class="size-4 opacity-70" aria-hidden="true" />Due date
                      </Label>
                    </dt>
                    <dd class="flex min-h-9 min-w-0 flex-wrap items-center gap-1">
                      <DayInput
                        id="ticket-due"
                        :key="ticket.id"
                        :class="due === 'overdue' ? 'text-red-700 dark:text-red-300' : due === 'soon' ? 'text-amber-800 dark:text-amber-300' : undefined"
                        :value="draft.dueDate"
                        :disabled="!editable"
                        data-testid="ticket-due"
                        @save="onDueDate"
                        @leave="flushTyped"
                      />
                      <span
                        v-if="due"
                        :class="[
                          'shrink-0 rounded px-1.5 py-0.5 text-xs font-medium',
                          due === 'overdue' ? 'bg-red-100 text-red-700 dark:bg-red-950 dark:text-red-300' : 'bg-amber-100 text-amber-800 dark:bg-amber-950 dark:text-amber-300',
                        ]"
                      >{{ due === "overdue" ? "Overdue" : "Due soon" }}</span>
                      <!-- Together, so on a phone they wrap below the date instead of squeezing it. -->
                      <div v-if="draft.dueDate" class="ml-auto flex max-w-full flex-wrap items-center gap-1">
                        <AddToCalendarMenu
                          v-if="calendarEvent"
                          :event="calendarEvent"
                          :file-name="`${ticket.key}.ics`"
                          :disabled="draft.dueDate !== ticket.dueDate"
                        />
                        <Button
                          v-if="editable"
                          variant="ghost"
                          size="sm"
                          class="text-muted-foreground hover:text-foreground"
                          data-testid="ticket-due-clear"
                          @click="clearDueDate"
                        >
                          Clear
                        </Button>
                      </div>
                    </dd>
                  </template>
                  <template v-else-if="field.key === 'priority'">
                    <dt class="flex h-9 items-center gap-2 text-muted-foreground">
                      <Flag class="size-4 opacity-70" aria-hidden="true" />Priority
                    </dt>
                    <dd class="flex min-h-9 items-center">
                      <Select :model-value="draft.priority ?? 'none'" :disabled="!editable" @update:model-value="onPriority">
                        <SelectTrigger size="sm" :class="selectValueClass" aria-label="Priority" data-testid="ticket-priority">
                          <SelectValue>
                            <template v-if="draft.priority">
                              <component :is="PRIORITY_ICON[draft.priority].icon" :class="['size-4', PRIORITY_ICON[draft.priority].class]" aria-hidden="true" />
                              <span>{{ draft.priority }}</span>
                            </template>
                            <span v-else class="text-muted-foreground">No priority</span>
                          </SelectValue>
                        </SelectTrigger>
                        <SelectContent>
                          <SelectItem value="none">No priority</SelectItem>
                          <SelectItem v-for="p in TICKET_PRIORITIES" :key="p" :value="p">
                            <component :is="PRIORITY_ICON[p].icon" :class="['size-4', PRIORITY_ICON[p].class]" aria-hidden="true" />{{ p }}
                          </SelectItem>
                        </SelectContent>
                      </Select>
                    </dd>
                  </template>
                  <template v-else-if="field.type">
                    <!-- From the top: a long name takes more lines, and its value starts beside the first. -->
                    <dt class="flex min-h-9 items-start py-2">
                      <Label :for="`field-${field.key}`" class="min-w-0 items-start gap-2 leading-5 font-normal text-muted-foreground">
                        <component :is="fieldIcon(field)" class="mt-0.5 size-4 shrink-0 opacity-70" aria-hidden="true" />
                        <span class="min-w-0 wrap-anywhere">{{ field.name }}</span>
                      </Label>
                    </dt>
                    <dd class="min-w-0">
                      <!-- Keyed by ticket: something wrong typed on one doesn't stay on screen for the next. -->
                      <CustomFieldValue
                        :id="`field-${field.key}`"
                        :key="ticket.id"
                        :field="field"
                        :value="valueOf(field.key)"
                        :editable="editable"
                        @save="(value, now) => onField(field.key, value, now)"
                        @leave="flushTyped"
                      />
                    </dd>
                  </template>
                </template>
              </dl>
              <!-- A value nobody sees would be missed (a due date): the board hides these, this ticket has them. -->
              <Button
                v-if="stillHidden.length || opened"
                variant="ghost"
                size="sm"
                class="-ml-2 text-muted-foreground hover:text-foreground"
                :aria-expanded="!stillHidden.length"
                data-testid="hidden-fields"
                @click="toggleHidden"
              >
                <component :is="stillHidden.length ? ChevronDown : ChevronUp" class="size-4" aria-hidden="true" />
                {{ stillHidden.length ? `${stillHidden.length} hidden ${stillHidden.length === 1 ? "field" : "fields"}` : "Show fewer fields" }}
              </Button>
            </div>

            <div class="flex min-w-0 flex-col gap-8 @5xl:col-start-1 @5xl:row-start-2">
              <section class="flex flex-col gap-2" data-testid="ticket-description">
                <h3 class="flex items-center gap-3 font-display text-[15px] font-semibold tracking-tight after:h-px after:flex-1 after:bg-border">Description</h3>
                <DescriptionEditor
                  v-if="editable || draft.description"
                  ref="descriptionEditor"
                  :content="draft.description"
                  :revision="editorRevision"
                  :editable="editable"
                  :upload-image="uploadImage"
                  :templates="templates"
                  @update:content="onDescription"
                  @blur="flush"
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

              <!-- Keyed: another ticket is a new list, not one whose every entry animates out and in (#174). -->
              <TicketTimeline
                :key="ticket.id"
                :people="assignable ?? []"
                :board-id="ticket.boardId"
                :ticket-id="ticket.id"
                :can-comment="!ticket.isArchived && can('TicketComment')"
                :revision="`${ticket.version}:${ticket.updatedAt}`"
              />

              <p class="-mt-4 pl-10 text-xs text-muted-foreground">{{ created }}</p>
            </div>
          </div>
        </div>

        <!-- Quiet actions on the left, Delete apart on the right: red, but not a filled button. On a phone the four only fit
             on one line without their icons. -->
        <div
          class="flex shrink-0 flex-wrap items-center gap-1 border-t px-3 py-4 sm:px-5 max-sm:pb-[max(1rem,env(safe-area-inset-bottom))] max-sm:[&>button]:px-2 max-sm:[&>button>svg]:hidden"
          data-testid="ticket-actions"
        >
          <Button
            v-if="!ticket.isArchived && can('RecurringManage')"
            variant="ghost"
            size="sm"
            class="text-muted-foreground hover:text-foreground"
            :disabled="busy"
            data-testid="ticket-repeat"
            @click="onRepeat"
          >
            <Repeat class="size-4" /> Repeat
          </Button>
          <Button
            v-if="can('TicketCreate')"
            variant="ghost"
            size="sm"
            class="text-muted-foreground hover:text-foreground"
            :disabled="busy || duplicating"
            data-testid="ticket-duplicate"
            @click="onDuplicate"
          >
            <CopyPlus class="size-4" /> Duplicate
          </Button>
          <template v-if="can('TicketEdit')">
            <Button
              v-if="ticket.isArchived"
              variant="outline"
              size="sm"
              :disabled="busy"
              data-testid="ticket-restore"
              @click="setArchived(false)"
            >
              <ArchiveRestore class="size-4" /> Restore
            </Button>
            <Button
              v-else
              variant="ghost"
              size="sm"
              class="text-muted-foreground hover:text-foreground"
              :disabled="busy"
              data-testid="ticket-archive"
              @click="setArchived(true)"
            >
              <Archive class="size-4" /> Archive
            </Button>
          </template>
          <Button
            v-if="can('TicketDelete')"
            variant="ghost"
            size="sm"
            class="ml-auto text-destructive hover:bg-destructive/10 hover:text-destructive focus-visible:ring-destructive/30 dark:hover:bg-destructive/15"
            :disabled="busy"
            data-testid="ticket-delete"
            @click="confirmDelete = true"
          >
            <Trash2 class="size-4" /> Delete
          </Button>
        </div>
      </template>

      <div v-else class="flex flex-col" data-testid="ticket-panel-loading">
        <SheetTitle class="sr-only">Loading ticket</SheetTitle>
        <SheetDescription class="sr-only">The ticket is loading.</SheetDescription>
        <div class="flex h-14 items-center gap-2 border-b pr-2 pl-4 sm:pl-6">
          <Skeleton class="size-5 rounded-[5px]" />
          <Skeleton class="h-4 w-28" />
          <SheetClose as-child>
            <Button variant="ghost" size="icon" class="ml-auto size-8 text-muted-foreground hover:text-foreground max-sm:size-10">
              <X class="size-4.5" aria-hidden="true" />
              <span class="sr-only">Close</span>
            </Button>
          </SheetClose>
        </div>
        <div class="flex flex-col gap-3 px-4 pt-6 sm:px-6">
          <Skeleton class="h-7 w-3/4" />
          <Skeleton class="h-8 w-28 rounded-full" />
          <Skeleton class="mt-5 h-4 w-1/2" />
          <Skeleton class="h-4 w-2/5" />
          <Skeleton class="h-4 w-1/3" />
        </div>
      </div>
    </SheetContent>
  </Sheet>

  <AlertDialog v-model:open="confirmDelete">
    <AlertDialogContent>
      <AlertDialogHeader>
        <AlertDialogTitle>Delete {{ ticket?.key }}?</AlertDialogTitle>
        <AlertDialogDescription>
          It disappears for everyone, with its comments and files. {{ RESTORABLE }} To only keep it out of sight, archive it instead.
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
