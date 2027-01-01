<script setup lang="ts">
import { computed, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { useIntervalFn } from "@vueuse/core";
import { keepPreviousData, useQuery } from "@tanstack/vue-query";
import BoardFilterBar from "@/components/boards/BoardFilterBar.vue";
import TicketCalendar from "@/components/calendar/TicketCalendar.vue";
import { useCalendarPeriod } from "@/composables/useCalendarPeriod";
import { useDueDateMoves } from "@/composables/useDueDateMoves";
import { toApiError } from "@/lib/apiError";
import { todayIn } from "@/lib/dueDates";
import { NO_FILTERS, activeFilterCount, filtersToQuery, isSearchable, parseFilters, pruneFilters, ticketMatcher, type Filters } from "@/lib/filters";
import { queryClient } from "@/lib/queryClient";
import { CALENDAR_KEY, calendarService, type CalendarTickets } from "@/services/calendar";
import type { Ticket } from "@/services/tickets";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";

/**
 * The tickets of every board you can see, on their due date (business-rules#Calendar, #256). Each board has its own
 * calendar too, with live updates; this one reads again when you come back to the tab.
 */
const route = useRoute();
const router = useRouter();
const auth = useAuthStore();
const workspace = useWorkspaceStore();

const today = ref(todayIn(auth.user?.workspaceTimeZone));
function refreshToday() {
  const now = todayIn(auth.user?.workspaceTimeZone);
  if (now !== today.value) today.value = now;
}
useIntervalFn(refreshToday, 60_000);
const { period, go, goToday, setMode } = useCalendarPeriod(today);

/** Not yet in the address, as on the board: a second tick in an open menu builds on the first. */
const requested = ref<Filters | null>(null);
const chosen = computed(() => requested.value ?? parseFilters(route.query));
function setFilters(next: Filters) {
  requested.value = next;
  void router.replace({ query: filtersToQuery(next, route.query) }).finally(() => {
    if (requested.value === next) requested.value = null;
  });
}

// The server looks for the text: it also finds descriptions and comments, which a ticket in a list doesn't carry.
const q = computed(() => (isSearchable(chosen.value.q) ? chosen.value.q : ""));
// Another month keeps showing the one before it until it arrives: the days they share don't flash.
const query = useQuery(
  {
    queryKey: [CALENDAR_KEY, computed(() => period.value.from), computed(() => period.value.to), q],
    queryFn: ({ queryKey, signal }) => calendarService.get(String(queryKey[1]), String(queryKey[2]), String(queryKey[3]), signal),
    placeholderData: keepPreviousData,
    staleTime: 0, // coming back from a ticket whose date was just changed must show that
  },
  queryClient,
);
const data = computed(() => query.data.value);
const failed = computed(() => (query.error.value ? toApiError(query.error.value).message : null));
const load = () => void query.refetch();

/** Labels belong to one board and the calendar already is about due dates: here you choose boards instead. */
const filters = computed<Filters>(() => ({
  ...pruneFilters(chosen.value, {
    boardIds: workspace.boardsLoaded ? new Set(workspace.boards.map((b) => b.id)) : null,
    labelIds: new Set(),
    personIds: data.value ? new Set(data.value.people.map((p) => p.id)) : null,
    userId: auth.user?.id,
  }),
  due: [],
}));

const boards = computed(() => new Map((data.value?.boards ?? []).map((b) => [b.id, b] as const)));
const boardOf = (t: Ticket) => boards.value.get(t.boardId);
const isDone = (t: Ticket) => boardOf(t)?.columns.find((c) => c.id === t.columnId)?.category === "Done";

const { moving, withMoves, move } = useDueDateMoves({
  // In this period at once, and then a fresh copy of it: a request still running may be from before the move.
  changed(ticket) {
    queryClient.setQueriesData<CalendarTickets>({ queryKey: [CALENDAR_KEY] }, (old) => old && { ...old, tickets: old.tickets.map((t) => (t.id === ticket.id ? ticket : t)) });
    void queryClient.invalidateQueries({ queryKey: [CALENDAR_KEY] });
  },
  reload: load,
});
const matches = computed(() =>
  ticketMatcher({ ...filters.value, q: "" }, { userId: auth.user?.id, timeZone: auth.user?.workspaceTimeZone, today: today.value, isDone: () => false }),
);
const tickets = computed(() => withMoves(data.value?.tickets ?? []).filter(matches.value));
const nothingMatches = computed(() => activeFilterCount(filters.value) > 0 && !!data.value && !query.isPlaceholderData.value && !tickets.value.length);

/** On its own board, like a ticket of My tasks; Back comes back to this month with these filters. */
const to = (t: Ticket) => `/b/${boardOf(t)?.prefix}/${t.key}`;
const canMove = (t: Ticket) => !!boardOf(t)?.canEdit && !moving.value.has(t.id);
</script>

<template>
  <div class="enter-children-fade flex h-full flex-col" data-testid="calendar-page">
    <BoardFilterBar :filters="filters" :people="data?.people ?? []" :labels="[]" :boards="workspace.boards" :user-id="auth.user?.id" @change="setFilters" />
    <p v-if="nothingMatches" class="px-4 pt-3 text-sm text-muted-foreground sm:px-6" data-testid="filters-hide-all">
      No tickets in this {{ period.mode }} match these filters.
      <button class="underline" @click="setFilters(NO_FILTERS)">Clear them</button>
    </p>
    <p v-if="failed && data" class="px-4 pt-3 text-sm text-destructive sm:px-6" data-testid="calendar-error">
      {{ failed }} <button class="underline" @click="load">Try again</button>
    </p>
    <TicketCalendar
      :tickets="tickets"
      :period="period"
      :today="today"
      :to="to"
      :is-done="isDone"
      :can-move="canMove"
      :board-of="boardOf"
      :loading="query.isFetching.value && (!data || query.isPlaceholderData.value)"
      :pending="!data"
      :error="data ? null : failed"
      @go="go"
      @today="goToday"
      @mode="setMode"
      @move="move"
      @retry="load"
    />
  </div>
</template>
