<script setup lang="ts">
import { computed, ref } from "vue";
import { useIntervalFn } from "@vueuse/core";
import { useQuery } from "@tanstack/vue-query";
import { queryClient } from "@/lib/queryClient";
import { CalendarDays, CircleCheck, Loader2 } from "@lucide/vue";
import BoardMark from "@/components/common/BoardMark.vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { formatDueDate, todayIn } from "@/lib/dueDates";
import { groupTasks } from "@/lib/myTasks";
import { myTasksQuery, type MyTasks, type MyTasksBoard } from "@/services/myTasks";
import { ticketService, type Ticket } from "@/services/tickets";
import { useAuthStore } from "@/stores/auth";
import { vAutoAnimate } from "@/lib/autoAnimate";

/**
 * My tasks (business-rules#My tasks, #34): open tickets assigned to you on every board you can see,
 * grouped by due date in the workspace timezone, with the status changeable in place.
 */
const auth = useAuthStore();
const toast = useAppToast();

const busy = ref(new Set<string>());

// TanStack Query (#166): what My tasks showed last time shows at once while a fresh copy loads; the router may
// already have started the request. Coming back to the tab refreshes it, but not while a status is being saved.
const query = useQuery({ ...myTasksQuery, refetchOnWindowFocus: () => busy.value.size === 0 }, queryClient);
const boards = computed(() => new Map<string, MyTasksBoard>((query.data.value?.boards ?? []).map((b) => [b.id, b])));
const tickets = computed<Ticket[]>(() => query.data.value?.tickets ?? []);
// Also while Try again runs: a query without data goes back to pending when it fetches again.
const loading = computed(() => query.isPending.value);
const loaded = computed(() => query.data.value !== undefined);
const failed = computed(() => (query.error.value ? toApiError(query.error.value).message : null));
const load = () => void query.refetch();

/** This page's own change, kept in the shared copy: also what Home's count and the next visit show. */
function setTickets(change: (list: Ticket[]) => Ticket[]) {
  queryClient.setQueryData<MyTasks>(myTasksQuery.queryKey, (old) => (old ? { ...old, tickets: change(old.tickets) } : old));
}

const today = ref(todayIn(auth.user?.workspaceTimeZone));
useIntervalFn(() => {
  const now = todayIn(auth.user?.workspaceTimeZone);
  if (now !== today.value) today.value = now;
}, 60_000);

const groups = computed(() => groupTasks(tickets.value, today.value));

const boardOf = (t: Ticket) => boards.value.get(t.boardId);
const columnOf = (t: Ticket) => boardOf(t)?.columns.find((c) => c.id === t.columnId);

/** A new status: the bottom of that column. Done takes it off this page. */
async function onStatus(ticket: Ticket, value: unknown) {
  const columnId = String(value);
  if (columnId === ticket.columnId || busy.value.has(ticket.id)) return;
  busy.value = new Set(busy.value).add(ticket.id);
  try {
    // A refresh still running started before this move: its answer mustn't put the old status back.
    await queryClient.cancelQueries({ queryKey: myTasksQuery.queryKey });
    const moved = await ticketService.move(ticket.boardId, ticket.id, columnId, null, null);
    const category = boardOf(moved)?.columns.find((c) => c.id === moved.columnId)?.category;
    if (category === "Done" || moved.isArchived) {
      setTickets((list) => list.filter((t) => t.id !== moved.id));
      toast.success(`${moved.key} is done`);
    } else {
      setTickets((list) => list.map((t) => (t.id === moved.id ? moved : t)));
    }
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    // Gone, archived or changed meanwhile; or it failed after a refresh was cancelled for it (above): either
    // way a fresh copy, so nothing stays out of date.
    load();
  } finally {
    const next = new Set(busy.value);
    next.delete(ticket.id);
    busy.value = next;
  }
}

const dueClass = (groupId: string) =>
  groupId === "overdue"
    ? "bg-red-500/12 text-red-700 dark:bg-red-400/15 dark:text-red-300"
    : groupId === "today"
      ? "bg-amber-400/20 text-amber-800 dark:bg-amber-400/15 dark:text-amber-300"
      : "text-muted-foreground";

const boardCount = computed(() => new Set(tickets.value.map((t) => t.boardId)).size);
const overdueCount = computed(() => groups.value.find((g) => g.id === "overdue")?.tickets.length ?? 0);
</script>

<template>
  <div class="page-container gap-8" data-testid="my-tasks">
    <LoadingState v-if="loading && !loaded" :rows="5" />
    <ErrorState v-else-if="failed && !loaded" :message="failed" @retry="load()" />
    <EmptyState
      v-else-if="!tickets.length"
      :icon="CircleCheck"
      title="Nothing assigned to you"
      description="Open tickets assigned to you on any board show up here, soonest due first."
    />
    <template v-else>
      <header class="flex flex-col gap-1">
        <h2 class="page-title">
          {{ tickets.length }} open {{ tickets.length === 1 ? "ticket" : "tickets" }}
        </h2>
        <p class="text-sm text-muted-foreground">
          Assigned to you on {{ boardCount }} {{ boardCount === 1 ? "board" : "boards" }}<template v-if="overdueCount">,
            <span class="font-medium text-destructive">{{ overdueCount }} overdue</span></template>.
        </p>
      </header>
      <section v-for="g in groups" :key="g.id" class="flex flex-col gap-2" :data-testid="`tasks-${g.id}`">
        <h3 class="flex items-center gap-2 px-1 font-display text-sm font-semibold" :class="g.id === 'overdue' ? 'text-destructive' : ''">
          {{ g.title }}
          <span class="count-pill font-sans">{{ g.tickets.length }}</span>
        </h3>
        <!-- A ticket set to Done slides out and the rest close up (#174). -->
        <ul v-auto-animate class="list-card">
          <li
            v-for="t in g.tickets"
            :key="t.id"
            class="flex flex-col gap-2 px-4 py-3 transition-colors hover:bg-foreground/2.5 dark:hover:bg-white/3 sm:flex-row sm:items-center sm:gap-4"
            :data-testid="`task-${t.key}`"
          >
            <RouterLink
              :to="`/b/${boardOf(t)?.prefix}/${t.key}`"
              class="group flex min-w-0 flex-1 items-start gap-3 rounded-md outline-none focus-visible:ring-3 focus-visible:ring-ring/80"
            >
              <StatusGlyph v-if="columnOf(t)" :category="columnOf(t)!.category" class="mt-0.5 size-4" />
              <div class="min-w-0 flex-1">
                <p class="truncate text-sm font-medium group-hover:underline group-hover:decoration-ring group-hover:decoration-2 group-hover:underline-offset-2">{{ t.title }}</p>
                <div class="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-muted-foreground">
                  <span class="font-mono">{{ t.key }}</span>
                  <span class="flex min-w-0 items-center gap-1.5">
                    <BoardMark v-if="boardOf(t)" :prefix="boardOf(t)!.prefix" class="size-4 rounded-[4px] text-[7px]" />
                    <span class="truncate">{{ boardOf(t)?.name }}</span>
                  </span>
                  <span
                    v-if="t.dueDate"
                    class="inline-flex items-center gap-1 rounded-md font-medium"
                    :class="[dueClass(g.id), g.id === 'overdue' || g.id === 'today' ? 'px-1.5 py-0.5' : '']"
                    data-testid="task-due"
                  ><CalendarDays class="size-3" aria-hidden="true" /> Due {{ formatDueDate(t.dueDate) }}</span>
                </div>
              </div>
            </RouterLink>
            <div class="flex shrink-0 items-center gap-2 pl-7 sm:pl-0">
              <Loader2 v-if="busy.has(t.id)" class="size-4 animate-spin text-muted-foreground" />
              <Select
                :model-value="t.columnId"
                :disabled="!boardOf(t)?.canEdit || busy.has(t.id)"
                @update:model-value="(v) => onStatus(t, v)"
              >
                <SelectTrigger size="sm" class="w-full sm:w-40" :aria-label="`Status of ${t.key}`" :data-testid="`task-status-${t.key}`">
                  <SelectValue :placeholder="columnOf(t)?.name" />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem v-for="c in boardOf(t)?.columns ?? []" :key="c.id" :value="c.id">
                    <StatusGlyph :category="c.category" />{{ c.name }}
                  </SelectItem>
                </SelectContent>
              </Select>
            </div>
          </li>
        </ul>
      </section>
    </template>
  </div>
</template>
