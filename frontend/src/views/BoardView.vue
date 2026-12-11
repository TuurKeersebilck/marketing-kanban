<script setup lang="ts">
import { computed, nextTick, ref, watch } from "vue";
import { useEventListener } from "@vueuse/core";
import { VueDraggable, type SortableEvent } from "vue-draggable-plus";
import { useRoute, useRouter } from "vue-router";
import { Archive, Loader2, Settings, SearchX } from "@lucide/vue";
import BacklogRow from "@/components/tickets/BacklogRow.vue";
import ColumnAddTicket from "@/components/tickets/ColumnAddTicket.vue";
import TicketCard from "@/components/tickets/TicketCard.vue";
import TicketPanel from "@/components/tickets/TicketPanel.vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { useBoard } from "@/composables/useBoard";
import { usePageTitle } from "@/composables/usePageTitle";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { boardService } from "@/services/boards";
import { ticketNumberFromKey, ticketService, type Ticket } from "@/services/tickets";
import { toApiError } from "@/lib/apiError";
import { useAuthStore } from "@/stores/auth";

const route = useRoute();
const router = useRouter();
const auth = useAuthStore();
const toast = useAppToast();
const prefix = computed(() => String(route.params.prefix ?? ""));
const { board, loading, notFound, error, load, apply, can, title } = useBoard(prefix);
usePageTitle(title);

/** Two tabs on one view: the board shows every column except the Backlog, the Backlog tab only that one. */
const tab = computed(() => (route.name === "board-backlog" ? "backlog" : "board"));
const boardColumns = computed(() => board.value?.columns.filter((c) => c.category !== "Backlog") ?? []);
const backlogColumn = computed(() => board.value?.columns.find((c) => c.category === "Backlog") ?? null);
const showSettings = computed(() => can("BoardManage") || can("BoardManageMembers"));

/** The board's active tickets in board order (column, then position), as the server confirmed them. */
const tickets = ref<Ticket[]>([]);
const ticketsError = ref<string | null>(null);
let latestTickets = 0;
async function loadTickets() {
  const b = board.value;
  const request = ++latestTickets;
  if (!b) {
    tickets.value = [];
    return;
  }
  try {
    const loaded = await ticketService.list(b.id);
    if (request === latestTickets) {
      tickets.value = loaded;
      ticketsError.value = null;
      rebuild();
    }
  } catch (err) {
    if (request === latestTickets) ticketsError.value = toApiError(err).message;
  }
}
watch(() => board.value?.id, () => {
  tickets.value = [];
  void loadTickets();
}, { immediate: true });

/**
 * What each column shows. `tickets` is what the server confirmed; these lists are the view, which
 * SortableJS changes during a drag (optimistic). They are rebuilt from `tickets` once no move is
 * running: after a success that is the server's order, after a failure it is the rollback.
 */
const lists = ref<Record<string, Ticket[]>>({});
const dragging = ref(false);
const movesInFlight = ref(0);
function rebuild() {
  if (dragging.value || movesInFlight.value > 0) return; // done when the last move settles
  const next: Record<string, Ticket[]> = {};
  for (const c of board.value?.columns ?? []) next[c.id] = [];
  for (const t of tickets.value) next[t.columnId]?.push(t);
  lists.value = next;
}
watch(() => board.value?.columns, rebuild);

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
  const others = tickets.value.filter((t) => t.id !== ticket.id);
  tickets.value = ticket.isArchived ? others : [...others, ticket].sort(boardOrder);
  rebuild();
}
function removeTicket(id: string) {
  tickets.value = tickets.value.filter((t) => t.id !== id);
  rebuild();
}

const canMove = computed(() => can("TicketEdit"));

/** A drop: the lists already show it; tell the server its new neighbours there. */
async function onDragEnd(event: SortableEvent) {
  // Counted before `dragging` drops, so no reload can rebuild the lists (undoing the drop) before
  // the neighbours are read below.
  movesInFlight.value++;
  dragging.value = false;
  try {
    const b = board.value;
    const columnId = (event.to as HTMLElement).dataset.columnId;
    const ticketId = (event.item as HTMLElement).dataset.ticketId;
    if (!b || !columnId || !ticketId || (event.from === event.to && event.oldIndex === event.newIndex)) return;
    await nextTick(); // v-model has the drop now
    const list = lists.value[columnId] ?? [];
    const index = list.findIndex((t) => t.id === ticketId);
    if (index < 0) return;
    const beforeId = list[index - 1]?.id ?? null;
    const afterId = list[index + 1]?.id ?? null;
    try {
      const moved = await ticketService.move(b.id, ticketId, columnId, beforeId, afterId);
      if (board.value?.id === b.id) upsert(moved);
    } catch (err) {
      toast.error(toApiError(err).message);
    }
  } finally {
    movesInFlight.value--;
    rebuild();
  }
}

// No live updates until SignalR (Phase 4): coming back to the tab shows what others changed meanwhile.
useEventListener(document, "visibilitychange", () => {
  if (document.visibilityState === "visible" && !dragging.value && movesInFlight.value === 0) void loadTickets();
});

const openNumber = computed(() => {
  const key = route.params.ticketKey;
  return board.value && typeof key === "string" && key ? ticketNumberFromKey(key, board.value.prefix) : null;
});
const routeName = computed(() => (tab.value === "backlog" ? "board-backlog" : "board"));
function openTicket(ticket: Ticket) {
  void router.push({ name: routeName.value, params: { prefix: board.value!.prefix, ticketKey: ticket.key } });
}
/** `replace` after a bad link (missing ticket): Back must not land on it again and bounce. */
function closeTicket(replace = false) {
  if (!route.params.ticketKey) return;
  const to = { name: routeName.value, params: { prefix: board.value!.prefix } };
  void (replace ? router.replace(to) : router.push(to));
}

/** Ids on their way to the board, for the row's spinner. */
const movingToBoard = ref(new Set<string>());
async function moveToBoard(ticket: Ticket) {
  const b = board.value;
  if (!b || movingToBoard.value.has(ticket.id)) return;
  movingToBoard.value.add(ticket.id);
  try {
    const moved = await ticketService.moveToBoard(b.id, ticket.id);
    if (board.value?.id !== b.id) return;
    upsert(moved);
    const column = b.columns.find((c) => c.id === moved.columnId);
    toast.success(`${moved.key} moved to ${column?.name ?? "the board"}`);
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    // Moved on, archived or deleted by someone else: this page was stale.
    if (error.status === 409 || error.status === 404) void loadTickets();
  } finally {
    movingToBoard.value.delete(ticket.id);
  }
}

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
  <div class="flex h-full flex-col">
    <LoadingState v-if="loading && !board" :rows="3" label="Loading board" />
    <EmptyState
      v-else-if="notFound"
      :icon="SearchX"
      title="Board not found"
      description="It doesn't exist, or you aren't a member of it."
    />
    <ErrorState v-else-if="error" :message="error.message" @retry="load" />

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

      <div class="flex items-center justify-between gap-3 px-4 pt-4 sm:px-6">
        <div class="flex min-w-0 items-center gap-2">
          <h2 class="truncate text-lg font-semibold">{{ board.name }}</h2>
          <Badge variant="outline" class="font-mono">{{ board.prefix }}</Badge>
        </div>
        <Button v-if="showSettings" variant="ghost" size="sm" as-child data-testid="board-settings-link">
          <RouterLink :to="`/b/${board.prefix}/settings`"><Settings class="size-4" /> Settings</RouterLink>
        </Button>
      </div>

      <nav class="flex gap-1 border-b px-4 pt-3 sm:px-6" aria-label="Board views">
        <RouterLink
          v-for="t in [{ id: 'board', label: 'Board', to: `/b/${board.prefix}` }, { id: 'backlog', label: 'Backlog', to: `/b/${board.prefix}/backlog` }]"
          :key="t.id"
          :to="t.to"
          :class="[
            '-mb-px flex items-center gap-1.5 border-b-2 px-3 pb-2 text-sm font-medium transition-colors',
            tab === t.id ? 'border-primary text-foreground' : 'border-transparent text-muted-foreground hover:text-foreground',
          ]"
          :aria-current="tab === t.id ? 'page' : undefined"
          :data-testid="`tab-${t.id}`"
        >
          {{ t.label }}
          <span v-if="t.id === 'backlog' && backlogColumn" class="text-xs font-normal text-muted-foreground">
            {{ lists[backlogColumn.id]?.length ?? 0 }}
          </span>
        </RouterLink>
      </nav>

      <p v-if="ticketsError" class="px-4 pt-3 text-sm text-destructive sm:px-6" data-testid="tickets-error">
        {{ ticketsError }} <button class="underline" @click="loadTickets">Try again</button>
      </p>

      <div v-if="tab === 'backlog'" class="min-h-0 flex-1 overflow-y-auto p-4 sm:px-6" data-testid="backlog">
        <div v-if="backlogColumn" class="mx-auto flex max-w-3xl flex-col gap-2">
          <VueDraggable
            v-if="lists[backlogColumn.id]"
            v-model="lists[backlogColumn.id]!"
            tag="ol"
            group="backlog"
            handle=".backlog-handle"
            class="flex flex-col gap-2"
            :data-column-id="backlogColumn.id"
            :disabled="!canMove"
            :animation="150"
            ghost-class="opacity-40"
            data-testid="column-tickets"
            @start="dragging = true"
            @end="onDragEnd"
          >
            <li v-for="ticket in lists[backlogColumn.id]" :key="ticket.id" :data-ticket-id="ticket.id">
              <BacklogRow
                :ticket="ticket"
                :time-zone="auth.user?.workspaceTimeZone"
                :can-move="canMove"
                :moving="movingToBoard.has(ticket.id)"
                @open="openTicket(ticket)"
                @move-to-board="moveToBoard(ticket)"
              />
            </li>
          </VueDraggable>
          <p v-if="!lists[backlogColumn.id]?.length" class="py-6 text-center text-sm text-muted-foreground" data-testid="backlog-empty">
            The backlog is empty. Ideas that aren't planned yet go here.
          </p>
          <ColumnAddTicket
            v-if="can('TicketCreate')"
            :board-id="board.id"
            :column-id="backlogColumn.id"
            :column-name="backlogColumn.name"
            @created="upsert"
          />
        </div>
      </div>

      <div v-else class="flex min-h-0 flex-1 gap-3 overflow-x-auto p-4 sm:px-6" data-testid="board-columns">
        <section
          v-for="column in boardColumns"
          :key="column.id"
          class="flex max-h-full w-72 shrink-0 flex-col rounded-xl bg-muted/50 p-3"
          :data-testid="`column-${column.name}`"
        >
          <h3 class="mb-2 flex items-center justify-between text-sm font-medium">
            <span data-testid="column-title">{{ column.name }}</span>
            <span class="text-xs font-normal text-muted-foreground">{{ lists[column.id]?.length ?? 0 }}</span>
          </h3>
          <VueDraggable
            v-if="lists[column.id]"
            v-model="lists[column.id]!"
            tag="ol"
            group="tickets"
            class="flex min-h-10 flex-col gap-2 overflow-y-auto"
            :data-column-id="column.id"
            :disabled="!canMove"
            :animation="150"
            ghost-class="opacity-40"
            :delay="150"
            :delay-on-touch-only="true"
            data-testid="column-tickets"
            @start="dragging = true"
            @end="onDragEnd"
          >
            <li v-for="ticket in lists[column.id]" :key="ticket.id" :data-ticket-id="ticket.id">
              <TicketCard
                :ticket="ticket"
                :done="column.category === 'Done'"
                :time-zone="auth.user?.workspaceTimeZone"
                @open="openTicket(ticket)"
              />
            </li>
          </VueDraggable>
          <ColumnAddTicket
            v-if="can('TicketCreate')"
            :board-id="board.id"
            :column-id="column.id"
            :column-name="column.name"
            @created="upsert"
          />
          <p v-else-if="!lists[column.id]?.length" class="py-6 text-center text-xs text-muted-foreground">No tickets</p>
        </section>
      </div>

      <TicketPanel :board="board" :number="openNumber" @changed="upsert" @removed="removeTicket" @close="closeTicket" />
    </template>
  </div>
</template>
