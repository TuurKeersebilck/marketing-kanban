<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { Archive, Loader2, Settings, SearchX } from "@lucide/vue";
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

const route = useRoute();
const router = useRouter();
const toast = useAppToast();
const prefix = computed(() => String(route.params.prefix ?? ""));
const { board, loading, notFound, error, load, apply, can, title } = useBoard(prefix);
usePageTitle(title);

/** The board view shows every column except the Backlog (that is the Backlog tab, #18). */
const boardColumns = computed(() => board.value?.columns.filter((c) => c.category !== "Backlog") ?? []);
const showSettings = computed(() => can("BoardManage") || can("BoardManageMembers"));

/** The board's active tickets in board order (column, then position). Drag-and-drop arrives with #17. */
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
    }
  } catch (err) {
    if (request === latestTickets) ticketsError.value = toApiError(err).message;
  }
}
watch(() => board.value?.id, () => {
  tickets.value = [];
  void loadTickets();
}, { immediate: true });

const ticketsByColumn = computed(() => {
  const map = new Map<string, Ticket[]>();
  for (const t of tickets.value) map.set(t.columnId, [...(map.get(t.columnId) ?? []), t]);
  return map;
});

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
}
function removeTicket(id: string) {
  tickets.value = tickets.value.filter((t) => t.id !== id);
}

const openNumber = computed(() => {
  const key = route.params.ticketKey;
  return board.value && typeof key === "string" && key ? ticketNumberFromKey(key, board.value.prefix) : null;
});
function openTicket(ticket: Ticket) {
  void router.push({ name: "board", params: { prefix: board.value!.prefix, ticketKey: ticket.key } });
}
/** `replace` after a bad link (missing ticket): Back must not land on it again and bounce. */
function closeTicket(replace = false) {
  if (!route.params.ticketKey) return;
  const to = { name: "board", params: { prefix: board.value!.prefix } };
  void (replace ? router.replace(to) : router.push(to));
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

      <p v-if="ticketsError" class="px-4 pt-3 text-sm text-destructive sm:px-6" data-testid="tickets-error">
        {{ ticketsError }} <button class="underline" @click="loadTickets">Try again</button>
      </p>

      <div class="flex min-h-0 flex-1 gap-3 overflow-x-auto p-4 sm:px-6" data-testid="board-columns">
        <section
          v-for="column in boardColumns"
          :key="column.id"
          class="flex max-h-full w-72 shrink-0 flex-col rounded-xl bg-muted/50 p-3"
          :data-testid="`column-${column.name}`"
        >
          <h3 class="mb-2 flex items-center justify-between text-sm font-medium">
            <span data-testid="column-title">{{ column.name }}</span>
            <span class="text-xs font-normal text-muted-foreground">{{ ticketsByColumn.get(column.id)?.length ?? 0 }}</span>
          </h3>
          <ol class="flex min-h-0 flex-col gap-2 overflow-y-auto">
            <li v-for="ticket in ticketsByColumn.get(column.id) ?? []" :key="ticket.id">
              <TicketCard :ticket="ticket" @open="openTicket(ticket)" />
            </li>
          </ol>
          <ColumnAddTicket
            v-if="can('TicketCreate')"
            :board-id="board.id"
            :column-id="column.id"
            :column-name="column.name"
            @created="upsert"
          />
          <p v-else-if="!ticketsByColumn.get(column.id)?.length" class="py-6 text-center text-xs text-muted-foreground">No tickets</p>
        </section>
      </div>

      <TicketPanel :board="board" :number="openNumber" @changed="upsert" @removed="removeTicket" @close="closeTicket" />
    </template>
  </div>
</template>
