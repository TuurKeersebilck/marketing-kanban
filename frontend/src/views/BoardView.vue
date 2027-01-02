<script setup lang="ts">
import { computed, nextTick, ref, useTemplateRef, watch } from "vue";
import { useEventListener, useIntervalFn } from "@vueuse/core";
import { VueDraggable, type SortableEvent } from "vue-draggable-plus";
import { useRoute, useRouter } from "vue-router";
import { Archive, ArrowLeft, Columns3, Inbox, List, Loader2, Lock, Settings, SearchX, UserRound } from "@lucide/vue";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import TicketCalendar from "@/components/calendar/TicketCalendar.vue";
import BoardFilterBar from "@/components/boards/BoardFilterBar.vue";
import BoardAddColumn from "@/components/boards/BoardAddColumn.vue";
import BoardColumnHeader from "@/components/boards/BoardColumnHeader.vue";
import BoardSkeleton from "@/components/boards/BoardSkeleton.vue";
import ArchivedRow from "@/components/tickets/ArchivedRow.vue";
import ColumnAddTicket from "@/components/tickets/ColumnAddTicket.vue";
import SelectBox from "@/components/tickets/SelectBox.vue";
import SelectionBar from "@/components/tickets/SelectionBar.vue";
import ShowMore from "@/components/tickets/ShowMore.vue";
import TicketColumnList from "@/components/tickets/TicketColumnList.vue";
import TicketList from "@/components/tickets/TicketList.vue";
import TicketRow from "@/components/tickets/TicketRow.vue";
import type { TicketAction } from "@/components/tickets/TicketActionsMenu.vue";
import TicketPanel from "@/components/tickets/TicketPanel.vue";
import BoardActivity from "@/components/boards/BoardActivity.vue";
import RecurringDialog from "@/components/recurring/RecurringDialog.vue";
import RecurringList from "@/components/recurring/RecurringList.vue";
import type { RecurringTaskInput } from "@/services/recurring";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import SegmentedControl from "@/components/common/SegmentedControl.vue";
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
import BoardMark from "@/components/common/BoardMark.vue";
import BoardSubtitle from "@/components/boards/BoardSubtitle.vue";
import { Button } from "@/components/ui/button";
import { useBoard } from "@/composables/useBoard";
import { usePageTitle } from "@/composables/usePageTitle";
import { useApiCall } from "@/composables/useApiCall";
import { useBulkActions } from "@/composables/useBulkActions";
import { useAppToast } from "@/composables/useAppToast";
import { useCalendarPeriod } from "@/composables/useCalendarPeriod";
import { useDueDateMoves } from "@/composables/useDueDateMoves";
import { COLUMN_CATEGORY_LABELS, boardService, type Column, type ColumnCategory } from "@/services/boards";
import { useColumnActions } from "@/composables/useColumnActions";
import { droppedAtEnd, useColumnDropZones } from "@/composables/useColumnDropZones";
import { useGrowingList } from "@/composables/useGrowingList";
import { MAX_SELECTED, checkedState, useSelection } from "@/composables/useSelection";
import { pointerDrag, useActiveDrag } from "@/composables/usePointerDrag";
import { useBoardSearch } from "@/composables/useBoardSearch";
import { isNotOlder, useLiveBoard } from "@/composables/useLiveBoard";
import { useWorkspaceStore } from "@/stores/workspace";
import { ARCHIVED_PAGE, ticketNumberFromKey, ticketService, type Ticket, type UserRef } from "@/services/tickets";
import { labelService, type Label } from "@/services/labels";
import { ALL, UNASSIGNED, buildLanes, laneChange, lanesOf, type Lane } from "@/lib/lanes";
import { neighbours } from "@/lib/neighbours";
import { RESTORABLE } from "@/lib/deletions";
import { toApiError } from "@/lib/apiError";
import { ME, NO_FILTERS, activeFilterCount, isSearchable, filtersToQuery, parseFilters, pruneFilters, sameFilters, ticketMatcher, type Filters } from "@/lib/filters";
import { todayIn } from "@/lib/dueDates";
import { forgetBoard, keepBoard, keptBoard } from "@/lib/keptBoard";
import { useAuthStore } from "@/stores/auth";

const route = useRoute();
const router = useRouter();
const auth = useAuthStore();
const toast = useAppToast();
const prefix = computed(() => String(route.params.prefix ?? ""));
/** The tickets of the board being opened, asked for together with the board instead of after it (#181). */
let early: { id: string; tickets: Promise<Ticket[]> } | null = null;
/** Followed live from that moment too, or a change made while the board loads would be missed. */
const openingId = ref<string>();
/**
 * Tickets changed here since the latest list request went out (null: gone from the board). Its answer may
 * be from before those changes, so they are put over it (#147).
 */
let changedSinceRequest = new Map<string, Ticket | null>();
/** Those that came onto the board here meanwhile (created, restored): the answer may not have them yet. */
let addedSinceRequest = new Set<string>();
function listRequested() {
  changedSinceRequest = new Map();
  addedSinceRequest = new Set();
}
const { board, loading, notFound, error, load, apply, can, title } = useBoard(prefix, (id) => {
  const loading = ticketService.list(id);
  loading.catch(() => {}); // loadTickets handles it; not at all when the board itself fails
  early = { id, tickets: loading };
  openingId.value = id;
  listRequested();
});
usePageTitle(title);

/**
 * One view for every tab: the board shows every column except the Backlog, the Backlog tab only that
 * one, Calendar both on their due date (#256), Archived the archived tickets (business-rules#Tickets), Recurring the templates, and Activity
 * what happened on the board (#232) and what was deleted (#231): that one has no tab, Board settings opens it (#287).
 */
const TABS = { board: "board", "board-backlog": "backlog", "board-calendar": "calendar", "board-archived": "archived", "board-recurring": "recurring", "board-activity": "activity" } as const;
const tab = computed(() => TABS[route.name as keyof typeof TABS] ?? "board");
const tabs = computed(() => {
  const base = `/b/${board.value?.prefix}`;
  return [
    { id: "board", label: "Board", to: base },
    { id: "backlog", label: "Backlog", to: `${base}/backlog` },
    { id: "calendar", label: "Calendar", to: `${base}/calendar` },
    { id: "archived", label: "Archived", to: `${base}/archived` },
    { id: "recurring", label: "Recurring", to: `${base}/recurring` },
  ];
});
const boardColumns = computed(() => board.value?.columns.filter((c) => c.category !== "Backlog") ?? []);
const backlogColumn = computed(() => board.value?.columns.find((c) => c.category === "Backlog") ?? null);
/** "Repeat" in the side panel: a new template filled in from the ticket. */
const repeatOpen = ref(false);
const repeatFrom = ref<Partial<RecurringTaskInput> | null>(null);
const recurringList = ref<InstanceType<typeof RecurringList> | null>(null);
function onRepeat(ticket: Ticket) {
  repeatFrom.value = {
    title: ticket.title,
    description: ticket.description,
    columnId: ticket.columnId,
    priority: ticket.priority,
    assigneeIds: ticket.assignees.filter((a) => !a.isDisabled).map((a) => a.id),
    labelIds: ticket.labels.map((l) => l.id),
    startDate: ticket.dueDate && ticket.dueDate >= today.value ? ticket.dueDate : today.value,
  };
  repeatOpen.value = true;
}
function onRepeated() {
  void recurringList.value?.load();
}

/** On an archived board nobody manages anything, but whoever may delete it does that in its settings. */
const showSettings = computed(() => can("BoardManage") || can("BoardManageMembers") || can("BoardDelete"));

/**
 * Columns managed from the board itself (#91): the same calls and rules as Board settings → Columns,
 * for people with BoardManage only. Each answer is the whole board.
 */
const canManageColumns = computed(() => can("BoardManage"));
const columnActions = useColumnActions(() => board.value, apply);
async function renameColumn(column: Column, name: string) {
  if (await columnActions.rename(column, name)) toast.success(`Column renamed to ${name}`);
}
async function recategoriseColumn(column: Column, category: ColumnCategory) {
  const label = COLUMN_CATEGORY_LABELS[category as keyof typeof COLUMN_CATEGORY_LABELS];
  // A column that becomes Done completes its tickets on the server: reload them.
  if (await columnActions.recategorise(column, category)) {
    toast.success(`${column.name} is now ${label}`);
    void loadTickets();
  }
}
async function deleteColumn(column: Column) {
  if (await columnActions.remove(column.id)) toast.success(`${column.name} deleted`);
}
async function addColumn(name: string, category: ColumnCategory) {
  const updated = await columnActions.add(name, category);
  if (updated) toast.success(`${name} added`);
  return updated;
}

/**
 * Column order for dragging headers (status view): a copy SortableJS may change during a drag, put
 * back in step with the board whenever no column drag runs. A drop sends the new neighbour; a refusal
 * puts the server's order back.
 */
const columnOrder = ref<Column[]>([]);
const draggingColumn = ref(false);
/** From the drop until the server answers: a live update meanwhile would snap the columns back for a moment. */
const movingColumn = ref(false);
function syncColumnOrder() {
  if (!draggingColumn.value && !movingColumn.value) columnOrder.value = [...boardColumns.value];
}
watch(boardColumns, syncColumnOrder, { immediate: true });
async function onColumnDragEnd(event: SortableEvent) {
  draggingColumn.value = false;
  const id = (event.item as HTMLElement).dataset.columnId;
  if (!id || event.oldIndex === event.newIndex) return syncColumnOrder();
  movingColumn.value = true;
  try {
    await nextTick(); // v-model has the drop now
    const index = columnOrder.value.findIndex((c) => c.id === id);
    const afterId = index > 0 ? columnOrder.value[index - 1]!.id : null;
    await columnActions.moveAfter(id, afterId);
  } finally {
    movingColumn.value = false;
    syncColumnOrder(); // the server's order, also after a refusal
  }
}

/** The board's active tickets in board order (column, then position), as the server confirmed them. */
const tickets = ref<Ticket[]>([]);
const ticketsError = ref<string | null>(null);
/** False until the board's tickets are known: before that, "No tickets" would be a guess (#181). */
const ticketsReady = ref(false);
let latestTickets = 0;
async function loadTickets() {
  const b = board.value;
  const request = ++latestTickets;
  if (!b) {
    tickets.value = [];
    return;
  }
  const running = early?.id === b.id ? early.tickets : null;
  early = null;
  if (!running) listRequested();
  try {
    const loaded = await (running ?? ticketService.list(b.id));
    if (request === latestTickets) {
      tickets.value = withLocalChanges(loaded);
      ticketsError.value = null;
      ticketsReady.value = true;
      rebuild();
    }
  } catch (err) {
    if (request === latestTickets) {
      ticketsError.value = toApiError(err).message;
      ticketsReady.value = true;
    }
  }
}
/**
 * The list with the changes made meanwhile. The list wins where it is newer: a ticket it has in a newer
 * state, and a ticket it no longer has although it was on the board all along (someone else took it off).
 * On equal times the change here wins: a reorder within a column doesn't touch `updatedAt`, and the list
 * may be from before it. Someone else's reorder in that moment still arrives as its own live update.
 */
function withLocalChanges(loaded: Ticket[]) {
  if (!changedSinceRequest.size) return loaded;
  const merged = new Map(loaded.map((t) => [t.id, t] as const));
  for (const [id, local] of changedSinceRequest) {
    const listed = merged.get(id);
    if (!local) merged.delete(id);
    else if (listed ? isNotOlder(local, listed) : addedSinceRequest.has(id)) {
      if (local.isArchived) merged.delete(id);
      else merged.set(id, local);
    }
  }
  return [...merged.values()].sort(boardOrder);
}
watch(() => board.value?.id, (id) => {
  const kept = id ? keptBoard(id) : undefined;
  tickets.value = kept?.tickets ?? [];
  ticketsReady.value = !!kept;
  void loadTickets();
}, { immediate: true });

/**
 * What each column shows. `tickets` is what the server confirmed; these lists are the view, which
 * SortableJS changes during a drag (optimistic). They are rebuilt from `tickets` once no move is
 * running: after a success that is the server's order, after a failure it is the rollback.
 */
const lists = ref<Record<string, Ticket[]>>({});
const dragging = ref(false);
// The whole column under the pointer takes the card, not only its list of cards.
useColumnDropZones(dragging);
useActiveDrag(computed(() => dragging.value || draggingColumn.value));
const movesInFlight = ref(0);

/** Lists are keyed by lane and column (lib/lanes). */
const listKey = (laneId: string, columnId: string) => `${laneId}:${columnId}`;

/**
 * Group by status or by assignee (business-rules#Swimlanes), remembered per user per board in this
 * browser. By assignee: a lane per person with tickets on the board (by name), then Unassigned.
 */
type GroupBy = "status" | "assignee";
const groupBy = ref<GroupBy>("status");
const groupByKey = computed(() => (board.value && auth.user ? `mk.groupBy.${auth.user.id}.${board.value.id}` : null));
function setGroupBy(value: GroupBy) {
  groupBy.value = value;
  if (groupByKey.value) localStorage.setItem(groupByKey.value, value);
  rebuild();
}

/** The Board tab as columns with cards or as a list (#257), remembered like the grouping. */
type ViewAs = "board" | "list";
const VIEWS = [{ value: "board", label: "Board", icon: Columns3 }, { value: "list", label: "List", icon: List }] as const;
const viewAs = ref<ViewAs>("board");
const viewAsKey = computed(() => (board.value && auth.user ? `mk.viewAs.${auth.user.id}.${board.value.id}` : null));
watch(viewAsKey, (key) => (viewAs.value = key && localStorage.getItem(key) === "list" ? "list" : "board"), { immediate: true });
function setViewAs(value: ViewAs) {
  viewAs.value = value;
  if (viewAsKey.value) localStorage.setItem(viewAsKey.value, value);
}
const asList = computed(() => tab.value === "board" && viewAs.value === "list");

/** The board's labels for the panel's picker; tickets carry their own labels for the chips. */
const labels = ref<Label[]>([]);
/** Whether `labels` is the board's list (not empty because it is loading or failed): filters prune by it. */
const labelsLoaded = ref(false);
async function loadLabels() {
  const id = board.value?.id;
  if (!id) return;
  try {
    const loaded = await labelService.list(id);
    if (board.value?.id === id) {
      labels.value = loaded;
      labelsLoaded.value = true;
    }
  } catch {
    // Not fatal: the picker then offers none.
  }
}
watch(() => board.value?.id, (id) => {
  labels.value = (id && keptBoard(id)?.labels) || [];
  labelsLoaded.value = false;
  void loadLabels();
}, { immediate: true });

/** For the pickers. A failure leaves them empty; assigning then says why. */
const assignable = ref<UserRef[]>([]);
const assignableLoaded = ref(false);
async function loadAssignable() {
  const id = board.value?.id;
  if (!id) return;
  try {
    const users = await ticketService.assignable(id);
    if (board.value?.id === id) {
      assignable.value = users;
      assignableLoaded.value = true;
    }
  } catch {
    // Not fatal: the board works without the pickers.
  }
}
watch(() => board.value?.id, (id) => {
  assignable.value = (id && keptBoard(id)?.assignable) || [];
  assignableLoaded.value = false;
  void loadAssignable();
}, { immediate: true });

/** The board access was lost to: an answer still on its way must not keep it again. */
let lostId: string | null = null;
/** What the page shows is what it starts from next time (#181). Not after a failed list: that shows none. */
watch([board, tickets, labels, assignable], () => {
  if (board.value && board.value.id !== lostId && ticketsReady.value && !ticketsError.value)
    keepBoard({ board: board.value, tickets: tickets.value, labels: labels.value, assignable: assignable.value });
});

/**
 * Filters (business-rules#Filters) live in the address, so a filtered board can be shared and Back
 * undoes a change. Everything below works on the tickets they let through.
 */
/** Who the assignee filter offers: everyone assignable, plus people still assigned here who no longer are. */
const people = computed<UserRef[]>(() => {
  const byId = new Map(assignable.value.map((u) => [u.id, u] as const));
  for (const t of tickets.value) for (const a of t.assignees) if (!byId.has(a.id)) byId.set(a.id, { id: a.id, displayName: a.displayName });
  return [...byId.values()].sort((a, b) => a.displayName.localeCompare(b.displayName));
});

/**
 * A change not yet in the address (`router.replace` is asynchronous): a second tick in an open menu
 * builds on the first instead of on the address that doesn't have it yet.
 */
const requested = ref<Filters | null>(null);
const known = computed(() => ({
  labelIds: labelsLoaded.value ? new Set(labels.value.map((l) => l.id)) : null,
  personIds: assignableLoaded.value ? new Set(people.value.map((p) => p.id)) : null,
  userId: auth.user?.id,
}));
/** For the saved filters (#261): what a shared link would leave out as well. */
const savedFilters = computed(() => (board.value ? { boardId: board.value.id, prune: (f: Filters) => pruneFilters(f, known.value) } : undefined));
/** The same object while the choices are the same, so opening a ticket doesn't rebuild every list. */
const filters = computed<Filters>((previous) => {
  const next = pruneFilters(requested.value ?? parseFilters(route.query), known.value);
  return previous && sameFilters(previous, next) ? previous : next;
});
const filterCount = computed(() => activeFilterCount(filters.value));
function setFilters(next: Filters) {
  requested.value = next;
  void router.replace({ query: filtersToQuery(next, route.query) }).finally(() => {
    if (requested.value === next) requested.value = null;
  });
}

/** Today in the workspace timezone, moved on when the date changes so a board left open overnight follows. */
const today = ref(todayIn(auth.user?.workspaceTimeZone));
function refreshToday() {
  const now = todayIn(auth.user?.workspaceTimeZone);
  if (now !== today.value) today.value = now;
}
useIntervalFn(refreshToday, 60_000);

/**
 * Goes up when something a card doesn't show, like the text of a comment, has changed (a card comes in that looks the same) or
 * can have changed (catching up after being away).
 */
const unseenChanges = ref(0);
/** Matches in descriptions and comments from the server; until it answers, title and key match on the client. */
const searchIds = useBoardSearch(
  computed(() => board.value?.id),
  computed(() => (isSearchable(filters.value.q) ? filters.value.q : "")),
  // Only while searching: an edited description, a comment, a new or restored ticket can change the answer.
  computed(() => (filters.value.q ? [unseenChanges.value, ...tickets.value.map((t) => `${t.id}:${t.version}:${t.badges.comments}`)].join() : "")),
);

const matches = computed(() =>
  ticketMatcher(filters.value, {
    searchIds: searchIds.value,
    userId: auth.user?.id,
    timeZone: auth.user?.workspaceTimeZone,
    today: today.value,
    isDone: (columnId) => board.value?.columns.find((c) => c.id === columnId)?.category === "Done",
  }),
);
const visible = computed(() => (filterCount.value ? tickets.value.filter(matches.value) : tickets.value));
/** What the Calendar tab shows (#256). */
const calendar = useCalendarPeriod(today);
const calendarPeriod = calendar.period;
/** The tabs the filter bar is on. */
const isFiltered = computed(() => tab.value === "board" || tab.value === "backlog" || tab.value === "calendar");
/** Hidden by the filters on this tab, while the tab has tickets: say so instead of "empty". */
const tabTickets = (list: Ticket[]) =>
  list.filter((t) => {
    if (tab.value === "calendar") return !!t.dueDate && calendarPeriod.value.includes(t.dueDate);
    return tab.value === "backlog" ? t.columnId === backlogColumn.value?.id : onBoard(t.columnId);
  });
const filtersHideAll = computed(
  () => isFiltered.value && filterCount.value > 0 && tabTickets(tickets.value).length > 0 && !tabTickets(visible.value).length,
);

/** Nothing planned at all; with filters on that hide everything, the note above says so instead. */
const backlogEmpty = computed(
  () => !!backlogColumn.value && !lists.value[listKey(ALL, backlogColumn.value.id)]?.length && !filtersHideAll.value,
);

/** The Backlog tab draws its first rows, more on scrolling (#269), like the columns do. */
const backlogList = computed<Ticket[]>({
  get: () => lists.value[listKey(ALL, backlogColumn.value?.id ?? "")] ?? [],
  set: (list) => (lists.value[listKey(ALL, backlogColumn.value!.id)] = list),
});
const backlogEnd = useTemplateRef<InstanceType<typeof ShowMore>>("backlogEnd");
const backlog = useGrowingList(backlogList, () => backlogEnd.value?.$el ?? null, { first: 40, step: 40 });
const { shown: backlogShown, hidden: backlogHidden } = backlog;
watch([tab, () => backlogColumn.value?.id], backlog.reset);

const onBoard = (columnId: string) => boardColumns.value.some((c) => c.id === columnId);
/** With an assignee filter on, only the chosen people's lanes: a shared ticket doesn't bring the others'. */
const lanes = computed<Lane[]>(() => {
  if (groupBy.value !== "assignee") return [{ id: ALL, name: "", isDisabled: false }];
  const all = buildLanes(visible.value, onBoard);
  if (!filters.value.assignee.length) return all;
  const chosen = new Set(filters.value.assignee.map((a) => (a === ME ? auth.user?.id : a))); // NONE is UNASSIGNED
  return all.filter((l) => chosen.has(l.id));
});

/** Each lane is a row of columns with cards: the first ones, the next on scrolling (#269). */
const lanesEnd = useTemplateRef<InstanceType<typeof ShowMore>>("lanesEnd");
const { shown: lanesShown, hidden: lanesHidden, more: moreLanes, reset: resetLanes } = useGrowingList(lanes, () => lanesEnd.value?.$el ?? null, { first: 4, step: 4 });
watch([tab, groupBy, () => board.value?.id], resetLanes);

function rebuild() {
  if (dragging.value || movesInFlight.value > 0) return; // done when the last move settles
  const next: Record<string, Ticket[]> = {};
  for (const c of board.value?.columns ?? []) {
    next[listKey(ALL, c.id)] = [];
    for (const lane of lanes.value) next[listKey(lane.id, c.id)] = [];
  }
  for (const t of visible.value)
    for (const lane of lanesOf(t, groupBy.value === "assignee", onBoard)) next[listKey(lane, t.columnId)]?.push(t);
  lists.value = next;
}
watch(() => board.value?.columns, rebuild);
watch(matches, rebuild);
// After `lanes` and `rebuild` exist: an immediate watcher runs at once.
watch(groupByKey, (key) => {
  groupBy.value = key && localStorage.getItem(key) === "assignee" ? "assignee" : "status";
  rebuild();
}, { immediate: true });

/** Column header counts: tickets, not cards (a shared ticket shows in several lanes); only those the filters show. */
const columnCount = (columnId: string) => visible.value.filter((t) => t.columnId === columnId).length;
/** Grouped by assignee: how many tickets a lane shows, for its header. */
const laneCount = (laneId: string) => boardColumns.value.reduce((n, c) => n + (lists.value[listKey(laneId, c.id)]?.length ?? 0), 0);

/** A ticket created while filters hide it would just vanish: say where it went. */
function onCreated(ticket: Ticket) {
  upsert(ticket);
  if (filterCount.value && !matches.value(ticket)) toast.success(`${ticket.key} created. Your filters hide it.`);
}


/**
 * The card's picker stays open, so ticks can follow each other fast: per ticket they run one after
 * another, so answers arrive in order and the last one shown is the server's latest state.
 */
const assignQueues = new Map<string, Promise<void>>();
function toggleAssignee(ticket: Ticket, userId: string, assign: boolean) {
  const run = (assignQueues.get(ticket.id) ?? Promise.resolve()).then(() => sendAssignee(ticket, userId, assign));
  assignQueues.set(ticket.id, run);
  void run.finally(() => {
    if (assignQueues.get(ticket.id) === run) assignQueues.delete(ticket.id);
  });
}
async function sendAssignee(ticket: Ticket, userId: string, assign: boolean) {
  const b = board.value;
  if (!b) return;
  try {
    const updated = assign ? await ticketService.assign(b.id, ticket.id, userId) : await ticketService.unassign(b.id, ticket.id, userId);
    if (board.value?.id === b.id) upsert(updated);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 409 || error.status === 404) void loadTickets();
  }
}

/** Board order: column position, then ticket position, both compared by code unit like the server's collation C. */
function boardOrder(a: Ticket, b: Ticket) {
  const columns = board.value?.columns ?? [];
  const ca = columns.findIndex((c) => c.id === a.columnId);
  const cb = columns.findIndex((c) => c.id === b.columnId);
  if (ca !== cb) return ca - cb;
  return a.position < b.position ? -1 : a.position > b.position ? 1 : a.number - b.number;
}

/** A server answer for one ticket: archived ones leave the board, others take their place in order. */
function upsert(ticket: Ticket) {
  upsertAll([ticket]);
}
function upsertAll(changed: Ticket[]) {
  const ids = new Set(changed.map((t) => t.id));
  const known = new Set(tickets.value.map((t) => t.id));
  for (const ticket of changed) {
    if (!known.has(ticket.id)) addedSinceRequest.add(ticket.id);
    changedSinceRequest.set(ticket.id, ticket);
  }
  const others = tickets.value.filter((t) => !ids.has(t.id));
  const active = changed.filter((t) => !t.isArchived);
  tickets.value = active.length ? [...others, ...active].sort(boardOrder) : others;
  latestArchived++; // a list request already running is from before this change
  if (archived.value)
    archived.value = [...changed.filter((t) => t.isArchived), ...archived.value.filter((t) => !ids.has(t.id))].sort(archivedOrder);
  rebuild();
}
function removeTicket(id: string) {
  tickets.value = tickets.value.filter((t) => t.id !== id);
  changedSinceRequest.set(id, null);
  latestArchived++;
  if (archived.value) archived.value = archived.value.filter((t) => t.id !== id);
  rebuild();
}

/**
 * The Archived tab: loaded when it is first shown and again when the tab comes back into view; kept in
 * step with archive, restore and delete from the panel meanwhile. Most recently archived first, as the
 * server sends it.
 */
const archived = ref<Ticket[] | null>(null);
/** Shown above the list: a failed reload keeps the rows already there. */
const archivedError = ref<string | null>(null);
const archivedTime = (t: Ticket) => (t.archivedAt ? Date.parse(t.archivedAt) : 0);
const archivedOrder = (a: Ticket, b: Ticket) => archivedTime(b) - archivedTime(a) || b.number - a.number;
/** Moved by every request and every local change: an answer from before either is dropped. */
let latestArchived = 0;
/** The last page came back full: there may be older ones (#37: the list grows for ever, so it comes in pages). */
const archivedMore = ref(false);
const loadingMoreArchived = ref(false);
/** Loads the list again, as many rows as are shown (at least a page), so a reload doesn't fold it back. */
async function loadArchived() {
  const b = board.value;
  if (!b) return;
  const request = ++latestArchived;
  try {
    const { tickets: loaded, more } = await ticketService.listArchivedUpTo(b.id, archived.value?.length ?? 0);
    if (request === latestArchived && board.value?.id === b.id) {
      archived.value = loaded;
      archivedMore.value = more;
      archivedError.value = null;
    }
  } catch (err) {
    if (request === latestArchived && board.value?.id === b.id) archivedError.value = toApiError(err).message;
  }
}
/** The next page after the last row shown. */
async function loadMoreArchived() {
  const b = board.value;
  const last = archived.value?.at(-1);
  if (!b || !last || loadingMoreArchived.value) return;
  const request = ++latestArchived;
  loadingMoreArchived.value = true;
  try {
    const page = await ticketService.listArchived(b.id, { after: last });
    if (request === latestArchived && board.value?.id === b.id && archived.value) {
      const known = new Set(archived.value.map((t) => t.id));
      archived.value = [...archived.value, ...page.filter((t) => !known.has(t.id))];
      archivedMore.value = page.length === ARCHIVED_PAGE;
      archivedError.value = null;
    }
  } catch (err) {
    if (request === latestArchived && board.value?.id === b.id) archivedError.value = toApiError(err).message;
  } finally {
    loadingMoreArchived.value = false;
  }
}
watch(() => board.value?.id, () => {
  archived.value = null;
  archivedMore.value = false;
  archivedError.value = null;
}); // a board switch drops the old list; the watcher below loads the new one
watch([tab, () => board.value?.id], () => {
  if (tab.value === "archived" && board.value) void loadArchived();
}, { immediate: true });
const columnName = (columnId: string) => board.value?.columns.find((c) => c.id === columnId)?.name ?? "";

/** Ids with a restore or delete running, for the row's spinner. */
const archivedBusy = ref(new Set<string>());
async function restoreArchived(ticket: Ticket) {
  const b = board.value;
  if (!b || archivedBusy.value.has(ticket.id)) return;
  archivedBusy.value.add(ticket.id);
  try {
    const restored = await ticketService.restore(b.id, ticket.id);
    if (board.value?.id !== b.id) return;
    upsert(restored);
    toast.successWithUndo(`${restored.key} restored to ${columnName(restored.columnId) || "the board"}`, () => void undoRestore(b.id, restored));
  } catch (err) {
    toast.error(toApiError(err).message);
    void loadArchived(); // restored or deleted by someone else meanwhile
  } finally {
    archivedBusy.value.delete(ticket.id);
  }
}
/** Undo on the restore toast: archive it again. Already archived again meanwhile is a no-op on the server. */
async function undoRestore(boardId: string, ticket: Ticket) {
  try {
    const again = await ticketService.archive(boardId, ticket.id);
    if (board.value?.id === boardId) upsert(again);
    toast.success(`Restore undone: ${again.key} is archived again`);
  } catch (err) {
    toast.error(toApiError(err).message);
  }
}
/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const deleting = ref<Ticket | null>(null);
const confirmDeleteOpen = ref(false);
function askDelete(ticket: Ticket) {
  deleting.value = ticket;
  confirmDeleteOpen.value = true;
}
async function deleteArchived() {
  const b = board.value, ticket = deleting.value;
  if (!b || !ticket || archivedBusy.value.has(ticket.id)) return;
  archivedBusy.value.add(ticket.id);
  try {
    await ticketService.remove(b.id, ticket.id);
    removeTicket(ticket.id);
    toast.success(`${ticket.key} deleted`);
  } catch (err) {
    toast.error(toApiError(err).message);
    void loadArchived();
  } finally {
    archivedBusy.value.delete(ticket.id);
  }
}

const canMove = computed(() => can("TicketEdit"));

/** The Calendar tab (#256). A ticket being dragged to another day is filtered by that day already, so it doesn't jump back. */
const { moving: movingDay, withMoves, move: moveToDay } = useDueDateMoves({
  changed: (ticket) => {
    if (board.value?.id === ticket.boardId) upsert(ticket);
  },
  reload: () => void loadTickets(),
  hides: (ticket) => board.value?.id === ticket.boardId && filterCount.value > 0 && !matches.value(ticket),
});
const calendarTickets = computed(() => (tab.value === "calendar" ? withMoves(tickets.value).filter((t) => t.dueDate && matches.value(t)) : []));
const isDone = (ticket: Ticket) => board.value?.columns.find((c) => c.id === ticket.columnId)?.category === "Done";
const calendarLink = (ticket: Ticket) => ({ name: "board-calendar", params: { prefix: board.value!.prefix, ticketKey: ticket.key }, query: route.query });
/** Nothing could be loaded: say that in place of the days, which would look as if nothing is due. */
const calendarFailed = computed(() => tab.value === "calendar" && !!ticketsError.value && !tickets.value.length);
const calendarHint = computed(() =>
  tickets.value.some((t) => t.dueDate) ? undefined : "No ticket on this board has a due date yet. Give one a due date and it shows here.",
);

/** A drop: the lists already show it; tell the server its new neighbours there. */
async function onDragEnd(event: SortableEvent) {
  // Counted before `dragging` drops, so no reload can rebuild the lists (undoing the drop) before
  // the neighbours are read below.
  movesInFlight.value++;
  dragging.value = false;
  try {
    const b = board.value;
    const to = event.to as HTMLElement;
    const columnId = to.dataset.columnId;
    const toLane = to.dataset.laneId ?? ALL;
    const fromLane = (event.from as HTMLElement).dataset.laneId ?? ALL;
    const ticketId = (event.item as HTMLElement).dataset.ticketId;
    const atEnd = droppedAtEnd(to);
    if (!b || !columnId || !ticketId || (event.from === event.to && event.oldIndex === event.newIndex && !atEnd)) return;

    const dropped = tickets.value.find((t) => t.id === ticketId);
    const change = dropped ? laneChange(dropped, fromLane, toLane) : null;
    if (change === "refused") {
      toast.error("A ticket with several assignees can't change lane by drag. Change its assignees in the ticket.");
      return; // the finally below puts it back
    }
    // A lane can belong to someone who can't be assigned any more (disabled, left): say so here,
    // instead of a server refusal that would also undo the status change in the same drop.
    if (change?.to && assignable.value.length && !assignable.value.some((u) => u.id === change.to)) {
      const name = lanes.value.find((l) => l.id === change.to)?.name ?? "This person";
      toast.error(`${name} can't be assigned on this board any more.`);
      return;
    }
    const lane = change ?? undefined;

    await nextTick(); // v-model has the drop now
    const key = listKey(toLane, columnId);
    if (atEnd) {
      const list = lists.value[key] ?? [];
      lists.value[key] = [...list.filter((t) => t.id !== ticketId), ...list.filter((t) => t.id === ticketId)];
    }
    const list = lists.value[key] ?? [];
    const index = list.findIndex((t) => t.id === ticketId);
    if (index < 0) return;
    const beforeId = list[index - 1]?.id ?? null;
    const afterId = list[index + 1]?.id ?? null;
    try {
      const moved = await ticketService.move(b.id, ticketId, columnId, beforeId, afterId, lane);
      if (board.value?.id === b.id) upsert(moved);
    } catch (err) {
      const error = toApiError(err);
      toast.error(error.message);
      if (error.code === "ASSIGNEES_CHANGED" || error.code === "TICKET_MULTI_ASSIGNEE") void loadTickets();
    }
  } finally {
    movesInFlight.value--;
    rebuild();
  }
}

/**
 * Live updates (#35). A whole-board reload waits until no drag or move is under way (it would undo
 * the drop); single cards merge at once (the lists rebuild when the move settles).
 */
const panel = ref<InstanceType<typeof TicketPanel> | null>(null);
const workspace = useWorkspaceStore();
/** The board and its tickets are asked for together, so one failing usually means both did. */
function retry() {
  if (error.value) void load();
  void loadTickets();
}
let reloadWhenSettled = false;
function reloadBoard() {
  if (dragging.value || movesInFlight.value > 0) {
    reloadWhenSettled = true;
    return;
  }
  reloadWhenSettled = false;
  unseenChanges.value++;
  void refreshBoard();
  void loadTickets();
  void loadLabels();
  void loadAssignable(); // someone may have joined or left the board
  if (tab.value === "archived") void loadArchived();
  void recurringList.value?.refresh();
}
watch([dragging, movesInFlight], () => {
  if (reloadWhenSettled) reloadBoard();
});
/** Name, prefix, columns or archived state may have changed: the board itself, and the address if its prefix did. */
async function refreshBoard() {
  const current = board.value;
  if (!current) return;
  try {
    const fresh = await boardService.get(current.id);
    if (board.value?.id !== fresh.id) return;
    apply(fresh);
    if (fresh.prefix !== current.prefix) {
      const key = route.params.ticketKey;
      const number = typeof key === "string" ? ticketNumberFromKey(key, current.prefix) : null;
      const ticketKey = number ? `${fresh.prefix}-${String(number).padStart(3, "0")}` : undefined;
      void router.replace({ name: routeName.value, params: { prefix: fresh.prefix, ...(ticketKey && { ticketKey }) }, query: route.query });
    }
  } catch (err) {
    const status = toApiError(err).status;
    if (status === 403 || status === 404) lostAccess();
  }
}
function lostAccess() {
  const name = board.value?.name ?? "this board";
  if (board.value) forgetBoard((lostId = board.value.id));
  toast.error(`You no longer have access to ${name}.`);
  void workspace.loadBoards();
  void router.push("/");
}
useLiveBoard(computed(() => board.value?.id ?? openingId.value), {
  ticketChanged(card) {
    const shown = tickets.value.find((t) => t.id === card.id) ?? archived.value?.find((t) => t.id === card.id);
    if (!isNotOlder(card, shown)) return;
    if (shown?.version === card.version && shown.badges.comments === card.badges.comments) unseenChanges.value++;
    upsert(card);
    void panel.value?.remoteChanged(card);
  },
  ticketDeleted(ticketId, deletedBy) {
    const open = tickets.value.find((t) => t.id === ticketId) ?? archived.value?.find((t) => t.id === ticketId);
    removeTicket(ticketId);
    if (open && openNumber.value === open.number) {
      // Your own delete (this tab or another) needs no notice: the panel's delete closes it too.
      if (deletedBy !== auth.user?.id) toast.info(`${open.key} was deleted.`);
      closeTicket(true);
    }
  },
  boardChanged: reloadBoard,
  reconnected: reloadBoard,
  accessLost: lostAccess,
});

// Coming back to the tab also catches up (a dropped connection, a laptop that slept).
useEventListener(document, "visibilitychange", () => {
  if (document.visibilityState !== "visible") return;
  refreshToday();
  if (tab.value === "archived") void loadArchived();
  void loadLabels(); // labels may have changed in Board settings meanwhile
  unseenChanges.value++;
  if (!dragging.value && movesInFlight.value === 0) void loadTickets();
});

const openNumber = computed(() => {
  const key = route.params.ticketKey;
  return board.value && typeof key === "string" && key ? ticketNumberFromKey(key, board.value.prefix) : null;
});
const routeName = computed(() => (tab.value === "board" ? "board" : (`board-${tab.value}` as const)));
function openTicket(ticket: Ticket) {
  void router.push({ name: routeName.value, params: { prefix: board.value!.prefix, ticketKey: ticket.key }, query: route.query });
}
/** `replace` after a bad link (missing ticket): Back must not land on it again and bounce. */
function closeTicket(replace = false) {
  if (!route.params.ticketKey) return;
  const to = { name: routeName.value, params: { prefix: board.value!.prefix }, query: route.query };
  void (replace ? router.replace(to) : router.push(to));
}

/** Ids on their way to the board, for the row's spinner. */
const movingToBoard = ref(new Set<string>());
async function moveToBoard(ticket: Ticket) {
  const b = board.value;
  if (!b || movingToBoard.value.has(ticket.id)) return;
  movingToBoard.value.add(ticket.id);
  // Its neighbours in the backlog now, for Undo: the server anchors on whichever is still there.
  const { above, below } = neighbours(tickets.value.filter((t) => t.columnId === ticket.columnId), ticket.id);
  try {
    const moved = await ticketService.moveToBoard(b.id, ticket.id);
    if (board.value?.id !== b.id) return;
    upsert(moved);
    const column = b.columns.find((c) => c.id === moved.columnId);
    toast.successWithUndo(`${moved.key} moved to ${column?.name ?? "the board"}`,
      () => void undoMove(b.id, moved, ticket.columnId, above, below, (back) => `${back.key} moved back to the backlog`));
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    // Moved on, archived or deleted by someone else: this page was stale.
    if (error.status === 409 || error.status === 404) void loadTickets();
  } finally {
    movingToBoard.value.delete(ticket.id);
  }
}

/** Undo on a "moved to" toast: back to its old spot in `columnId`, wherever it is now. */
async function undoMove(
  boardId: string, ticket: Ticket, columnId: string, above: string | null, below: string | null, done: (back: Ticket) => string,
) {
  try {
    const back = await ticketService.move(boardId, ticket.id, columnId, above, below);
    if (board.value?.id === boardId) upsert(back);
    toast.success(done(back));
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (board.value?.id === boardId && (error.status === 409 || error.status === 404)) void loadTickets();
  }
}

/**
 * Quick actions from a card's or backlog row's ⋯ menu (#145): the same calls as the panel, with Undo.
 * `quickBusy` holds the ids with one running, for the menu's spinner.
 */
const quickBusy = ref(new Set<string>());
const rowActions = computed<TicketAction[]>(() => [...(can("TicketCreate") ? ["duplicate" as const] : []), ...(canMove.value ? ["archive" as const] : [])]);
const cardActions = computed<TicketAction[]>(() => [...(canMove.value && backlogColumn.value ? ["backlog" as const] : []), ...rowActions.value]);
async function quickAction(ticket: Ticket, run: (boardId: string) => Promise<void>) {
  const b = board.value;
  if (!b || quickBusy.value.has(ticket.id)) return;
  quickBusy.value.add(ticket.id);
  try {
    await run(b.id);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    // Archived, moved or deleted by someone else: this page was stale.
    if (board.value?.id === b.id && (error.status === 409 || error.status === 404)) void loadTickets();
  } finally {
    quickBusy.value.delete(ticket.id);
  }
}
/** To the bottom of the backlog, like choosing Backlog as its status. Undo puts it back between its old neighbours. */
function moveToBacklog(ticket: Ticket) {
  const backlog = backlogColumn.value;
  if (!backlog) return;
  const { above, below } = neighbours(tickets.value.filter((t) => t.columnId === ticket.columnId), ticket.id);
  const from = columnName(ticket.columnId) || "the board";
  return quickAction(ticket, async (boardId) => {
    const moved = await ticketService.move(boardId, ticket.id, backlog.id, null, null);
    if (board.value?.id !== boardId) return;
    upsert(moved);
    toast.successWithUndo(`${moved.key} moved to the backlog`,
      () => void undoMove(boardId, moved, ticket.columnId, above, below, (back) => `${back.key} moved back to ${from}`));
  });
}
function duplicateTicket(ticket: Ticket) {
  return quickAction(ticket, async (boardId) => onDuplicated(ticket, await ticketService.duplicate(boardId, ticket.id)));
}
/** Also from the panel. The copy is right below the original, unless that was done or archived: then the message says where. */
function onDuplicated(original: Ticket, copy: Ticket) {
  const b = board.value;
  if (b?.id !== copy.boardId) return;
  upsert(copy);
  const elsewhere = original.isArchived || copy.columnId !== original.columnId ? `, in ${columnName(copy.columnId) || "the board"}` : "";
  const hidden = filterCount.value && !matches.value(copy) ? ". Your filters hide it." : "";
  toast.successWithOpen(`${original.key} duplicated as ${copy.key}${elsewhere}${hidden}`, () => {
    // Clicked later: maybe on another page or board by then.
    if (route.params.prefix === b.prefix && board.value?.id === b.id) openTicket(copy);
    else void router.push({ name: "board", params: { prefix: b.prefix, ticketKey: copy.key } });
  });
}
function archiveTicket(ticket: Ticket) {
  return quickAction(ticket, async (boardId) => {
    const done = await ticketService.archive(boardId, ticket.id);
    if (board.value?.id !== boardId) return;
    upsert(done);
    toast.successWithUndo(`${done.key} archived`, () => void undoArchive(boardId, done));
  });
}
/** Undo on the archive toast: back where it was. Restored meanwhile is a no-op on the server. */
async function undoArchive(boardId: string, ticket: Ticket) {
  try {
    const back = await ticketService.restore(boardId, ticket.id, true);
    if (board.value?.id === boardId) upsert(back);
    toast.success(`Archive undone: ${back.key} is back where it was`);
  } catch (err) {
    toast.error(toApiError(err).message);
  }
}

/** The Board tab as a list: what the filters show, without the backlog. */
const listTickets = computed(() => (asList.value ? visible.value.filter((t) => onBoard(t.columnId)) : []));
/** Changing several tickets at once (#257), in that list and on the Backlog tab. */
const selectable = computed(() => {
  if (!canMove.value) return [];
  return (asList.value ? listTickets.value : tab.value === "backlog" ? backlogList.value : []).map((t) => t.id);
});
const { selected, last: lastTicked, toggle, toggleAll, clear: clearSelection } = useSelection(selectable);
const selectedTickets = computed(() => tickets.value.filter((t) => selected.value.has(t.id)));
const bulk = useBulkActions({ boardId: computed(() => board.value?.id), tickets, changed: upsertAll, reload: () => void loadTickets() });
const bulkBusy = bulk.busy;
function onTick(fits: boolean) {
  if (!fits) toast.info(`${MAX_SELECTED} tickets selected`, "That is the most you can change at once.");
}
/** The bar goes, with the button or menu that had the focus: on to the last box that was ticked, or the list. */
const rowsBox = useTemplateRef<HTMLElement>("rowsBox");
watch(() => selected.value.size > 0, async (any) => {
  if (any) return;
  const focus = document.activeElement;
  // Nowhere: a button that is switched off while its action runs loses it.
  const had = !focus || focus === document.body || !!focus.closest("[data-testid=selection-bar]");
  await nextTick();
  if (!had || !rowsBox.value) return;
  const key = tickets.value.find((t) => t.id === lastTicked.value)?.key;
  const box = key && rowsBox.value.querySelector<HTMLElement>(`[aria-label="Select ${key}"]`);
  (box || rowsBox.value).focus({ preventScroll: true });
}, { flush: "sync" });

const { execute: restore, loading: restoring } = useApiCall((id: string) => boardService.restore(id), { errorToast: true });
async function onRestore() {
  if (!board.value) return;
  const updated = await restore(board.value.id);
  if (updated) {
    apply(updated);
    toast.success(`${updated.name} restored`);
  }
}
</script>

<template>
  <div class="enter-children-fade flex h-full flex-col">
    <BoardSkeleton v-if="(loading && !board) || (board && !ticketsReady && isFiltered)" />
    <EmptyState
      v-else-if="notFound"
      :icon="SearchX"
      title="Board not found"
      description="It doesn't exist, or you aren't a member of it."
    />
    <ErrorState v-else-if="error && !board" :message="error.message" @retry="load" />

    <template v-else-if="board">
      <div
        v-if="board.isArchived"
        class="flex flex-wrap items-center justify-between gap-2 border-b bg-muted/60 px-4 py-2 text-sm"
        data-testid="archived-banner"
      >
        <span class="flex items-center gap-2"><Archive class="size-4" /> This board is archived and read-only.</span>
        <Button v-if="can('BoardArchive')" size="sm" variant="outline" :disabled="restoring" data-testid="restore-board" @click="onRestore">
          <Loader2 v-if="restoring" class="size-4 animate-spin" />
          Restore
        </Button>
      </div>

      <!-- The board's identity: its monogram, its name in the display face, its ticket prefix. -->
      <div class="flex items-center justify-between gap-3 px-4 pt-3 sm:px-6 sm:pt-4">
        <div class="flex min-w-0 items-center gap-3">
          <BoardMark :prefix="board.prefix" class="size-8 rounded-[0.625rem] text-[11px] sm:size-9 sm:text-xs" />
          <div class="flex min-w-0 items-baseline gap-2">
            <h2 class="truncate text-xl leading-tight font-semibold sm:text-2xl" data-testid="board-name">{{ board.name }}</h2>
            <span class="shrink-0 font-mono text-xs font-medium text-muted-foreground">{{ board.prefix }}</span>
          </div>
        </div>
        <div class="flex shrink-0 items-center gap-1">
          <!-- On a phone next to the name: at the end of the tabs nobody finds it there. -->
          <SegmentedControl v-if="tab === 'board'" class="sm:hidden" icon-only label="Show as" testid="view-as-phone" :options="VIEWS" :model-value="viewAs" @update:model-value="setViewAs" />
          <Button v-if="showSettings" variant="ghost" size="sm" class="text-muted-foreground hover:text-foreground" as-child data-testid="board-settings-link">
            <RouterLink :to="`/b/${board.prefix}/settings`"><Settings class="size-4" /> <span class="max-sm:sr-only">Board settings</span></RouterLink>
          </Button>
        </div>
      </div>

      <!-- Under the name, not under the monogram; on a phone it needs the whole width. -->
      <BoardSubtitle v-if="board.subtitle" :text="board.subtitle" class="px-4 pt-1.5 sm:pt-0.5 sm:pr-6 sm:pl-18" />

      <!-- The divider is an inset shadow, not a border: the row scrolls sideways (which clips), and a tab's underline must cover it in full. -->
      <nav
        class="scrollbar-hidden flex items-end gap-4 overflow-x-auto overflow-y-hidden sm:gap-5 px-4 pt-2 shadow-[inset_0_-1px_0_var(--color-border)] sm:px-6"
        aria-label="Board views"
        @focusin="(e: FocusEvent) => (e.target as HTMLElement).scrollIntoView({ block: 'nearest', inline: 'nearest' })"
      >
        <RouterLink
          v-for="t in tabs"
          :key="t.id"
          :to="{ path: t.to, query: filtersToQuery(filters) }"
          :class="[
            'relative flex h-10 shrink-0 items-center gap-1.5 text-sm transition-colors focus-visible:outline-none focus-visible:after:bg-ring',
            'after:absolute after:inset-x-0 after:bottom-0 after:h-0.75 after:rounded-t-full after:transition-colors',
            tab === t.id
              ? 'font-semibold text-foreground after:bg-highlight'
              : 'font-medium text-muted-foreground hover:text-foreground hover:after:bg-border',
          ]"
          :aria-current="tab === t.id ? 'page' : undefined"
          :data-testid="`tab-${t.id}`"
        >
          {{ t.label }}
          <span
            v-if="t.id === 'backlog' && backlogColumn"
            class="count-pill"
          >
            {{ lists[listKey(ALL, backlogColumn.id)]?.length ?? 0 }}
          </span>
        </RouterLink>
        <div v-if="tab === 'board'" class="ml-auto flex shrink-0 items-center gap-2 self-center pl-2 text-xs">
          <template v-if="!asList">
            <span class="hidden font-medium text-muted-foreground xl:inline" aria-hidden="true">Group by</span>
            <SegmentedControl
              label="Group by"
              testid="group-by"
              :options="[{ value: 'status', label: 'Status' }, { value: 'assignee', label: 'Assignee' }]"
              :model-value="groupBy"
              @update:model-value="setGroupBy"
            />
          </template>
          <SegmentedControl class="max-sm:hidden" icon-only="max-xl" label="Show as" testid="view-as" :options="VIEWS" :model-value="viewAs" @update:model-value="setViewAs" />
        </div>
      </nav>

      <BoardFilterBar v-if="isFiltered" :filters="filters" :people="people" :labels="labels" :user-id="auth.user?.id" :saved="savedFilters" @change="setFilters" />
      <p v-if="filtersHideAll" class="px-4 pt-3 text-sm text-muted-foreground sm:px-6" data-testid="filters-hide-all">
        No tickets{{ tab === "calendar" ? ` in this ${calendarPeriod.mode}` : "" }} match these filters.
        <button class="underline" @click="setFilters(NO_FILTERS)">Clear them</button>
      </p>
      <p v-if="(ticketsError || error) && !calendarFailed" class="px-4 pt-3 text-sm text-destructive sm:px-6" data-testid="tickets-error">
        {{ ticketsError ?? error?.message }} <button class="underline" @click="retry">Try again</button>
      </p>

      <TicketCalendar
        v-if="tab === 'calendar'"
        :key="board.id"
        :tickets="calendarTickets"
        :period="calendarPeriod"
        :today="today"
        :to="calendarLink"
        :is-done="isDone"
        :can-move="(ticket: Ticket) => canMove && !movingDay.has(ticket.id)"
        :empty-hint="calendarHint"
        :filtered="filtersHideAll"
        :error="calendarFailed ? ticketsError : null"
        @go="calendar.go"
        @today="calendar.goToday"
        @mode="calendar.setMode"
        @move="moveToDay"
        @retry="retry"
      />

      <div v-else-if="tab === 'recurring'" class="min-h-0 flex-1 overflow-y-auto p-4 sm:px-6">
        <RecurringList
          ref="recurringList"
          :board-id="board.id"
          :columns="board.columns"
          :labels="labels"
          :people="assignable"
          :today="today"
          :can-manage="can('RecurringManage')"
        />
      </div>

      <div v-else-if="tab === 'activity'" class="min-h-0 flex-1 overflow-y-auto p-4 sm:px-6">
        <div v-if="can('BoardManage')" class="flex min-h-full flex-col gap-4">
          <div>
            <RouterLink
              :to="`/b/${board.prefix}/settings`"
              class="-ml-2 flex h-8 w-fit items-center gap-1.5 rounded-lg px-2 text-sm text-muted-foreground transition-colors outline-none hover:bg-accent hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80"
              data-testid="activity-back"
            >
              <ArrowLeft class="size-4" /> Back to Board settings
            </RouterLink>
            <h3 class="mt-2 font-display text-lg font-semibold tracking-tight">Activity</h3>
          </div>
          <BoardActivity :key="board.id" class="flex-1" :board-id="board.id" :prefix="board.prefix" @restored="reloadBoard" />
        </div>
        <div v-else class="flex min-h-full flex-col" data-testid="activity-not-allowed">
          <EmptyState
            :icon="Lock"
            title="Only for Board Admins"
            :description="board.isArchived ? 'An archived board is read-only: restore the board first.' : 'Here a Board Admin sees what happened on this board, and restores what was deleted.'"
          />
        </div>
      </div>

      <div v-else-if="tab === 'archived'" class="min-h-0 flex-1 overflow-y-auto p-4 sm:px-6" data-testid="archived">
        <!-- Empty: the whole tab, so the empty state is in the middle of it (#180). -->
        <div :class="['flex min-h-full flex-col gap-3', archived?.length !== 0 && 'max-w-5xl']">
          <p v-if="filterCount" class="text-sm text-muted-foreground" data-testid="archived-filters-note">
            Filters don't apply to archived tickets; they stay on for the board.
            <button class="underline" @click="setFilters(NO_FILTERS)">Clear them</button>
          </p>
          <p v-if="archivedError" class="text-sm text-destructive" data-testid="archived-error">
            {{ archivedError }} <button class="underline" @click="loadArchived">Try again</button>
          </p>
          <LoadingState v-if="!archived && !archivedError" />
          <template v-else-if="archived">
            <ul v-if="archived.length" class="list-card flex flex-col">
              <li v-for="ticket in archived" :key="ticket.id">
                <ArchivedRow
                  :ticket="ticket"
                  :column-name="columnName(ticket.columnId)"
                  :column-category="board.columns.find((c) => c.id === ticket.columnId)?.category"
                  :can-restore="can('TicketEdit')"
                  :can-delete="can('TicketDelete')"
                  :busy="archivedBusy.has(ticket.id)"
                  @open="openTicket(ticket)"
                  @restore="restoreArchived(ticket)"
                  @delete="askDelete(ticket)"
                />
              </li>
            </ul>
            <div v-else class="flex flex-1 flex-col" data-testid="archived-empty">
              <EmptyState
                :icon="Archive"
                title="No archived tickets"
                description="Archiving a ticket hides it from the board; it shows here and can be restored."
              />
            </div>
            <Button
              v-if="archived.length && archivedMore"
              variant="outline"
              class="self-center"
              :disabled="loadingMoreArchived"
              data-testid="archived-more"
              @click="loadMoreArchived"
            >
              <Loader2 v-if="loadingMoreArchived" class="size-4 animate-spin" />
              Show older
            </Button>
          </template>
        </div>
        <AlertDialog v-model:open="confirmDeleteOpen">
          <AlertDialogContent>
            <AlertDialogHeader>
              <AlertDialogTitle>Delete {{ deleting?.key }}?</AlertDialogTitle>
              <AlertDialogDescription>
                It disappears from the archive, with its comments and files. {{ RESTORABLE }}
              </AlertDialogDescription>
            </AlertDialogHeader>
            <AlertDialogFooter>
              <AlertDialogCancel>Cancel</AlertDialogCancel>
              <AlertDialogAction
                class="bg-destructive text-white hover:bg-destructive/90"
                data-testid="confirm-delete-archived"
                @click="deleteArchived"
              >
                Delete
              </AlertDialogAction>
            </AlertDialogFooter>
          </AlertDialogContent>
        </AlertDialog>
      </div>

      <div v-else-if="tab === 'backlog'" ref="rowsBox" tabindex="-1" class="min-h-0 flex-1 overflow-y-auto p-4 outline-none sm:px-6" data-testid="backlog">
        <!-- Empty: the text and the add button together in the middle of the tab (#180). -->
        <div v-if="backlogColumn" :class="['flex flex-col gap-1', backlogEmpty ? 'min-h-full justify-center' : 'max-w-5xl']">
          <!-- As far in as the boxes of the rows, which come after the handle. -->
          <div v-if="canMove && backlogList.length" class="flex min-h-8 items-center gap-2.5 pl-8.5 text-xs text-muted-foreground">
            <SelectBox
              :checked="checkedState(selectable, selected)"
              label="Select everything in the backlog"
              data-testid="select-all"
              @toggle="onTick(toggleAll(selectable))"
            />
            <span aria-hidden="true">Select all</span>
          </div>
          <VueDraggable
            v-if="lists[listKey(ALL, backlogColumn.id)]"
            v-model="backlogShown"
            v-bind="pointerDrag"
            tag="ol"
            group="backlog"
            handle=".backlog-handle"
            :class="['flex flex-col', backlogShown.length && 'list-card']"
            :data-column-id="backlogColumn.id"
            :disabled="!canMove"
            :animation="150"
            ghost-class="backlog-drop-slot"
            data-testid="column-tickets"
            @start="dragging = true"
            @end="onDragEnd"
          >
            <li v-for="ticket in backlogShown" :key="ticket.id" :data-ticket-id="ticket.id">
              <TicketRow
                :ticket="ticket"
                :time-zone="auth.user?.workspaceTimeZone"
                :can-move="canMove"
                :can-select="canMove"
                :selected="selected.has(ticket.id)"
                :data-testid="`backlog-${ticket.key}`"
                @select="(range) => onTick(toggle(ticket.id, range))"
                :moving="movingToBoard.has(ticket.id)"
                :actions="rowActions"
                :busy="quickBusy.has(ticket.id)"
                @open="openTicket(ticket)"
                @move-to-board="moveToBoard(ticket)"
                @duplicate="duplicateTicket(ticket)"
                @archive="archiveTicket(ticket)"
              />
            </li>
          </VueDraggable>
          <ShowMore v-if="backlogHidden" ref="backlogEnd" :hidden="backlogHidden" @more="backlog.more" />
          <div v-if="backlogEmpty" data-testid="backlog-empty">
            <EmptyState :icon="Inbox" title="The backlog is empty" description="Ideas that aren't planned yet go here." class="pt-0 pb-4" />
          </div>
          <ColumnAddTicket
            v-if="can('TicketCreate')"
            :class="backlogEmpty && 'mx-auto w-full max-w-xs [&>button]:justify-center'"
            :board-id="board.id"
            :column-id="backlogColumn.id"
            :column-name="backlogColumn.name"
            @created="onCreated"
          />
        </div>
      </div>

      <!-- No padding at the top: the column names stick there. -->
      <div v-else-if="asList" ref="rowsBox" tabindex="-1" class="min-h-0 flex-1 overflow-y-auto px-4 pb-4 outline-none sm:px-6">
        <TicketList
          :key="board.id"
          :columns="boardColumns"
          :tickets="listTickets"
          :can-select="canMove"
          :selected="selected"
          :time-zone="auth.user?.workspaceTimeZone"
          :actions="rowActions"
          :busy="quickBusy"
          @open="openTicket"
          @toggle="(ticket, range) => onTick(toggle(ticket.id, range))"
          @toggle-all="(ids) => onTick(toggleAll(ids))"
          @duplicate="duplicateTicket"
          @archive="archiveTicket"
        />
      </div>

      <!-- Phones snap one column at a time, but not during a drag: a snap would undo the drag's autoscroll. -->
      <div
        v-else-if="groupBy === 'status'"
        :class="['flex min-h-0 flex-1 gap-3 overflow-x-auto p-4 max-sm:scroll-px-4 max-sm:overscroll-x-contain sm:px-6', !dragging && !draggingColumn && 'max-sm:snap-x max-sm:snap-mandatory']"
        data-testid="board-columns"
      >
        <!-- Headers drag to reorder columns (#91); cards have their own lists inside, in another group. -->
        <VueDraggable
          v-model="columnOrder"
          v-bind="pointerDrag"
          class="flex gap-3"
          group="columns"
          handle=".column-drag-handle"
          filter="button, input"
          :prevent-on-filter="false"
          :disabled="!canManageColumns"
          :animation="150"
          :delay="150"
          :delay-on-touch-only="true"
          ghost-class="opacity-40"
          data-testid="board-column-order"
          @start="draggingColumn = true"
          @end="onColumnDragEnd"
        >
          <section
            v-for="(column, index) in columnOrder"
            :key="column.id"
            class="group/lane flex max-h-full w-72 shrink-0 snap-start flex-col rounded-2xl bg-lane p-2 max-sm:w-[calc(100vw-3.5rem)]"
            :data-column-id="column.id"
            :data-testid="`column-${column.name}`"
            data-drop-zone
          >
            <BoardColumnHeader
              :class="['mb-1 px-1.5 py-0.5', canManageColumns && 'column-drag-handle cursor-grab active:cursor-grabbing']"
              :column="column"
              :count="columnCount(column.id)"
              :can-manage="canManageColumns"
              :is-first="index === 0"
              :is-last="index === columnOrder.length - 1"
              @rename="(name) => renameColumn(column, name)"
              @recategorise="(category) => recategoriseColumn(column, category)"
              @move="(direction) => columnActions.moveBy(column.id, direction)"
              @delete="deleteColumn(column)"
            />
            <!-- A scroll box clips at its padding edge: the padding leaves room for a hovered card's shadow, which
                 fades out within it (the Add ticket button gets no top margin instead). No negative bottom margin:
                 the button would then cover the last card of a column that scrolls.
                 Never sideways: a card dropped from a column to the right slides in from outside the box for
                 ~150ms, which flashed a horizontal scrollbar where scrollbars are always shown (macOS with a mouse). -->
            <div class="-mx-3 min-h-0 overflow-x-hidden overflow-y-auto px-3 pt-1 pb-4">
              <TicketColumnList
                v-if="lists[listKey(ALL, column.id)]"
                v-model="lists[listKey(ALL, column.id)]!"
                :column-id="column.id"
                :lane-id="ALL"
                :no-empty-slot="can('TicketCreate')"
                :done="column.category === 'Done'"
                :can-move="canMove"
                :can-assign="canMove"
                :assignable="assignable"
                :time-zone="auth.user?.workspaceTimeZone"
                @start="dragging = true"
                @end="onDragEnd"
                @open="openTicket"
                :actions="cardActions"
                :busy="quickBusy"
                @toggle-assignee="toggleAssignee"
                @move-to-backlog="moveToBacklog"
                @duplicate="duplicateTicket"
                @archive="archiveTicket"
              />
            </div>
            <ColumnAddTicket
              v-if="can('TicketCreate')"
              :board-id="board.id"
              :column-id="column.id"
              :column-name="column.name"
              :empty="!dragging && lists[listKey(ALL, column.id)]?.length === 0"
              @created="onCreated"
            />
            <p v-else-if="!columnCount(column.id)" class="py-6 text-center text-xs text-muted-foreground">No tickets</p>
          </section>
        </VueDraggable>
        <BoardAddColumn v-if="canManageColumns" :add="addColumn" />
      </div>

      <!-- Grouped by assignee: one row of columns per lane; new tickets are added in the status view. -->
      <div v-else class="min-h-0 flex-1 overflow-auto px-4 pb-4 sm:px-6" data-testid="board-lanes">
        <!-- The top padding is on the sticky header row, so no strip of cards shows above it while scrolling. -->
        <div class="flex w-max flex-col gap-2">
          <div class="sticky top-0 z-10 flex gap-3 bg-background pt-4 pb-2 shadow-[0_1px_0_var(--color-border)]">
            <BoardColumnHeader
              v-for="(column, index) in boardColumns"
              :key="column.id"
              class="group/lane w-72 px-2.5"
              :column="column"
              :count="columnCount(column.id)"
              :can-manage="canManageColumns"
              :is-first="index === 0"
              :is-last="index === boardColumns.length - 1"
              :data-testid="`column-${column.name}`"
              @rename="(name) => renameColumn(column, name)"
              @recategorise="(category) => recategoriseColumn(column, category)"
              @move="(direction) => columnActions.moveBy(column.id, direction)"
              @delete="deleteColumn(column)"
            />
          </div>
          <!-- A lane: the person, then a row of cells, one per column. The header stays put while scrolling sideways. -->
          <section v-for="lane in lanesShown" :key="lane.id" class="flex flex-col gap-2 pt-3" :data-testid="`lane-${lane.name}`">
            <h4 class="sticky left-0 flex w-fit items-center gap-2.5 px-1 text-sm font-semibold">
              <AssigneeAvatars
                v-if="lane.id !== UNASSIGNED"
                class="[&_[data-slot=avatar]]:size-7 [&_[data-slot=avatar]]:text-[11px]"
                :assignees="[{ id: lane.id, displayName: lane.name, isDisabled: lane.isDisabled, avatarUrl: lane.avatarUrl }]"
              />
              <span v-else class="flex size-7 items-center justify-center rounded-full border border-dashed border-muted-foreground/50 text-muted-foreground" aria-hidden="true">
                <UserRound class="size-3.5" />
              </span>
              <span :class="lane.isDisabled && 'text-muted-foreground line-through'">{{ lane.name }}</span>
              <span v-if="lane.isDisabled" class="text-xs font-normal text-muted-foreground">(disabled)</span>
              <span class="count-pill">
                {{ laneCount(lane.id) }}<span class="sr-only"> tickets</span>
              </span>
            </h4>
            <div class="flex gap-3">
              <div v-for="column in boardColumns" :key="column.id" class="w-72 shrink-0 rounded-2xl bg-lane p-2" data-drop-zone>
                <TicketColumnList
                  v-if="lists[listKey(lane.id, column.id)]"
                  v-model="lists[listKey(lane.id, column.id)]!"
                  :column-id="column.id"
                  :lane-id="lane.id"
                  :done="column.category === 'Done'"
                  :can-move="canMove"
                  :can-assign="canMove"
                  :assignable="assignable"
                  :time-zone="auth.user?.workspaceTimeZone"
                  by-assignee
                  @start="dragging = true"
                  @end="onDragEnd"
                  @open="openTicket"
                  :actions="cardActions"
                  :busy="quickBusy"
                  @toggle-assignee="toggleAssignee"
                  @move-to-backlog="moveToBacklog"
                  @duplicate="duplicateTicket"
                  @archive="archiveTicket"
                />
              </div>
            </div>
          </section>
          <!-- As wide as all columns together, so in view it has to stay at the left, like the names. -->
          <ShowMore v-if="lanesHidden" ref="lanesEnd" class="sticky left-0 w-fit px-3" what="lanes" :hidden="lanesHidden" @more="moreLanes" />
        </div>
      </div>

      <SelectionBar
        v-if="selectedTickets.length"
        :tickets="selectedTickets"
        :columns="board.columns"
        :assignable="assignable"
        :labels="labels"
        :busy="bulkBusy"
        @change="(change, name) => bulk.run(change, name, selectedTickets)"
        @clear="clearSelection"
      />

      <TicketPanel
        ref="panel"
        :board="board"
        :number="openNumber"
        :assignable="assignable"
        :labels="labels"
        @labels-stale="loadLabels"
        @changed="upsert"
        @removed="removeTicket"
        @close="closeTicket"
        @repeat="onRepeat"
        @duplicated="onDuplicated"
      />
      <RecurringDialog
        v-model:open="repeatOpen"
        :board-id="board.id"
        :columns="board.columns"
        :labels="labels"
        :people="assignable"
        :today="today"
        :task="null"
        :prefill="repeatFrom"
        @saved="onRepeated"
      />
    </template>
  </div>
</template>

<style scoped>
/* Where a dragged backlog row will land: an empty tinted row, instead of a faded copy of it. */
.backlog-drop-slot {
  background: var(--color-lane);
  box-shadow: inset 0 0 0 2px color-mix(in oklab, var(--color-foreground) 10%, transparent);
}
.backlog-drop-slot > * {
  visibility: hidden;
}
</style>
