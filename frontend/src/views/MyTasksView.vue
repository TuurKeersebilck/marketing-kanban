<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { useEventListener, useIntervalFn } from "@vueuse/core";
import { CircleCheck, Loader2 } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { formatDueDate, todayIn } from "@/lib/dueDates";
import { groupTasks } from "@/lib/myTasks";
import { myTasksService, type MyTasksBoard } from "@/services/myTasks";
import { ticketService, type Ticket } from "@/services/tickets";
import { useAuthStore } from "@/stores/auth";

/**
 * My tasks (business-rules#My tasks, #34): open tickets assigned to you on every board you can see,
 * grouped by due date in the workspace timezone, with the status changeable in place.
 */
const auth = useAuthStore();
const toast = useAppToast();

const boards = ref(new Map<string, MyTasksBoard>());
const tickets = ref<Ticket[]>([]);
const loading = ref(true);
const failed = ref<string | null>(null);
const loaded = ref(false);

let latest = 0;
async function load() {
  const mine = ++latest;
  loading.value = true;
  try {
    const result = await myTasksService.get();
    if (mine !== latest) return;
    boards.value = new Map(result.boards.map((b) => [b.id, b]));
    tickets.value = result.tickets;
    failed.value = null;
    loaded.value = true;
  } catch (err) {
    if (mine === latest) failed.value = toApiError(err).message;
  } finally {
    if (mine === latest) loading.value = false;
  }
}
onMounted(load);
// Coming back to the tab: others may have assigned, moved or finished tickets meanwhile.
useEventListener(document, "visibilitychange", () => {
  if (document.visibilityState === "visible" && loaded.value && !busy.value.size) void load();
});

const today = ref(todayIn(auth.user?.workspaceTimeZone));
useIntervalFn(() => {
  const now = todayIn(auth.user?.workspaceTimeZone);
  if (now !== today.value) today.value = now;
}, 60_000);

const groups = computed(() => groupTasks(tickets.value, today.value));

const busy = ref(new Set<string>());
const boardOf = (t: Ticket) => boards.value.get(t.boardId);
const columnOf = (t: Ticket) => boardOf(t)?.columns.find((c) => c.id === t.columnId);

/** A new status: the bottom of that column. Done takes it off this page. */
async function onStatus(ticket: Ticket, value: unknown) {
  const columnId = String(value);
  if (columnId === ticket.columnId || busy.value.has(ticket.id)) return;
  busy.value = new Set(busy.value).add(ticket.id);
  try {
    const moved = await ticketService.move(ticket.boardId, ticket.id, columnId, null, null);
    const category = boardOf(moved)?.columns.find((c) => c.id === moved.columnId)?.category;
    if (category === "Done" || moved.isArchived) {
      tickets.value = tickets.value.filter((t) => t.id !== moved.id);
      toast.success(`${moved.key} is done`);
    } else {
      tickets.value = tickets.value.map((t) => (t.id === moved.id ? moved : t));
    }
  } catch (err) {
    const error = toApiError(err);
    toast.error(error.message);
    if (error.status === 404 || error.status === 409) void load(); // gone, archived or changed meanwhile
  } finally {
    const next = new Set(busy.value);
    next.delete(ticket.id);
    busy.value = next;
  }
}

const dueClass = (groupId: string) =>
  groupId === "overdue" ? "text-destructive" : groupId === "today" ? "text-amber-600 dark:text-amber-400" : "text-muted-foreground";
</script>

<template>
  <div class="mx-auto flex w-full max-w-4xl flex-col gap-6 px-4 py-6 sm:px-6" data-testid="my-tasks">
    <LoadingState v-if="loading && !loaded" />
    <ErrorState v-else-if="failed && !loaded" :message="failed" @retry="load" />
    <EmptyState
      v-else-if="!tickets.length"
      :icon="CircleCheck"
      title="Nothing assigned to you"
      description="Open tickets assigned to you on any board show up here, soonest due first."
    />
    <template v-else>
      <section v-for="g in groups" :key="g.id" :data-testid="`tasks-${g.id}`">
        <h2 class="mb-2 flex items-center gap-2 text-sm font-semibold">
          {{ g.title }}
          <span class="rounded-full bg-muted px-2 text-xs font-normal text-muted-foreground">{{ g.tickets.length }}</span>
        </h2>
        <ul class="divide-y rounded-xl border bg-card">
          <li
            v-for="t in g.tickets"
            :key="t.id"
            class="flex flex-col gap-2 px-4 py-3 sm:flex-row sm:items-center sm:gap-4"
            :data-testid="`task-${t.key}`"
          >
            <RouterLink :to="`/b/${boardOf(t)?.prefix}/${t.key}`" class="group min-w-0 flex-1">
              <div class="flex min-w-0 items-baseline gap-2">
                <span class="shrink-0 font-mono text-xs text-muted-foreground">{{ t.key }}</span>
                <span class="truncate text-sm font-medium group-hover:underline">{{ t.title }}</span>
              </div>
              <div class="mt-0.5 flex flex-wrap gap-x-2 text-xs text-muted-foreground">
                <span>{{ boardOf(t)?.name }}</span>
                <span v-if="t.dueDate" :class="dueClass(g.id)" data-testid="task-due">· Due {{ formatDueDate(t.dueDate) }}</span>
              </div>
            </RouterLink>
            <div class="flex shrink-0 items-center gap-2">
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
                  <SelectItem v-for="c in boardOf(t)?.columns ?? []" :key="c.id" :value="c.id">{{ c.name }}</SelectItem>
                </SelectContent>
              </Select>
            </div>
          </li>
        </ul>
      </section>
    </template>
  </div>
</template>
