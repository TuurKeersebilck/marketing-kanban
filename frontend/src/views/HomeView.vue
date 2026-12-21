<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import { storeToRefs } from "pinia";
import { useEventListener } from "@vueuse/core";
import { ArrowRight, ArrowUpRight, KanbanSquare, Plus } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import BoardMark from "@/components/common/BoardMark.vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import CreateBoardDialog from "@/components/boards/CreateBoardDialog.vue";
import { Button } from "@/components/ui/button";
import { toApiError } from "@/lib/apiError";
import { lastLoaded, PAGE_KEYS } from "@/lib/pageData";
import { boardService, type BoardOverview } from "@/services/boards";
import { myTasksService, type MyTasks } from "@/services/myTasks";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";

/**
 * Home (business-rules#Home, #86): the boards you can open, with what is on them. The counts link to
 * the board with the matching filter, so they agree with what the board then shows.
 */
const auth = useAuthStore();
const { boards: sidebarBoards, boardsLoaded: sidebarLoaded } = storeToRefs(useWorkspaceStore());
const boards = ref<BoardOverview[]>([]);
const loading = ref(true);
const loaded = ref(false);
const failed = ref<string | null>(null);
const createOpen = ref(false);
/** Open tickets assigned to you, counted like My tasks (the backlog included), which the tile links to. */
const assignedToYou = ref<number | null>(null);
/** "Now" for the greeting and the date; moved on at every reload, so a tab left open doesn't go stale. */
const now = ref(new Date());
const canCreate = computed(() => auth.can("BoardCreate"));

// Back on Home: what it showed last time at once, while a fresh copy loads (#166).
const previous = lastLoaded<BoardOverview[]>(PAGE_KEYS.overview);
if (previous) {
  boards.value = previous;
  assignedToYou.value = lastLoaded<MyTasks>(PAGE_KEYS.myTasks)?.tickets.length ?? null;
  loaded.value = true;
}

let latest = 0;
/** `fresh`: something changed, so a request still running from before can't be used (#166). */
async function load(fresh = true) {
  const mine = ++latest;
  loading.value = true;
  now.value = new Date();
  try {
    // My tasks only feeds one number: if it fails, the boards' own count stands in (see `assigned`).
    const [result, tasks] = await Promise.all([boardService.loadOverview({ fresh }), myTasksService.load({ fresh }).catch(() => null)]);
    if (mine !== latest) return;
    boards.value = result;
    assignedToYou.value = tasks ? tasks.tickets.length : null;
    failed.value = null;
    loaded.value = true;
  } catch (err) {
    if (mine === latest) failed.value = toApiError(err).message;
  } finally {
    if (mine === latest) loading.value = false;
  }
}

// Just opened: joins the request the router started for this page.
onMounted(() => load(false));
// A board created, renamed, archived or restored elsewhere in the app (the sidebar list follows those).
// Not the sidebar's own first load: Home has just asked for the same (#166).
let sidebarWasLoaded = sidebarLoaded.value;
watch(sidebarBoards, () => {
  if (sidebarWasLoaded && loaded.value) void load();
  sidebarWasLoaded = sidebarLoaded.value;
});
// Coming back to the tab: others may have moved tickets meanwhile.
useEventListener(document, "visibilitychange", () => {
  if (document.visibilityState === "visible" && loaded.value) void load();
});

const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? "" : "s"}`;

/* The greeting: your first name, the part of the day and today's date, both in the workspace timezone
   (like due dates), so they never disagree. */
const firstName = computed(() => auth.user?.displayName?.trim().split(/\s+/)[0] ?? "");
function inWorkspaceZone(options: Intl.DateTimeFormatOptions): string {
  try {
    return now.value.toLocaleString("en-GB", { ...options, timeZone: auth.user?.workspaceTimeZone });
  } catch {
    return now.value.toLocaleString("en-GB", options);
  }
}
const greeting = computed(() => {
  const hour = Number(inWorkspaceZone({ hour: "numeric", hourCycle: "h23" }));
  const part = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
  return firstName.value ? `${part}, ${firstName.value}` : part;
});
const today = computed(() => inWorkspaceZone({ weekday: "long", day: "numeric", month: "long" }));

/* What needs you, summed over the boards the overview already returned. */
const totals = computed(() =>
  boards.value.reduce(
    (t, b) => ({ mine: t.mine + b.mine, overdue: t.overdue + b.overdue, open: t.open + b.open, done: t.done + b.done }),
    { mine: 0, overdue: 0, open: 0, done: 0 },
  ),
);
/** The tile and the summary match My tasks; the per-board chips keep the board's own count (they link to the board). */
const assigned = computed(() => assignedToYou.value ?? totals.value.mine);
const summary = computed(() => {
  const { overdue } = totals.value;
  const mine = assigned.value;
  if (!mine && !overdue) return "Nothing is waiting on you right now. Here is where your boards stand.";
  const parts = [];
  if (mine) parts.push(`${plural(mine, "open ticket")} ${mine === 1 ? "is" : "are"} assigned to you`);
  if (overdue) parts.push(`${plural(overdue, "ticket")} ${overdue === 1 ? "is" : "are"} overdue on your boards`);
  return `${parts.join(", and ")}.`;
});
/** Share of a board's active work (open and done; the backlog isn't planned yet) that is done. */
const doneShare = (b: BoardOverview) => (b.open + b.done ? Math.round((b.done / (b.open + b.done)) * 100) : 0);
</script>

<template>
  <div class="page-container gap-8" data-testid="home">
    <LoadingState v-if="loading && !loaded" variant="cards" />
    <ErrorState v-else-if="failed && !loaded" :message="failed" @retry="load()" />
    <template v-else-if="!boards.length">
      <EmptyState
        v-if="canCreate"
        :icon="KanbanSquare"
        title="Start your first board"
        description="A board holds the tickets for one team or stream of work. Create one to start adding tickets."
        data-testid="home-empty-create"
      >
        <Button variant="highlight" data-testid="home-create-board" @click="createOpen = true"><Plus /> Create board</Button>
      </EmptyState>
      <EmptyState
        v-else
        :icon="KanbanSquare"
        title="No boards yet"
        description="You're not on any board yet. Ask a workspace admin to add you to one."
        data-testid="home-empty"
      />
    </template>
    <template v-else>
      <header class="flex flex-col gap-2">
        <p class="text-sm font-medium text-muted-foreground" data-testid="home-date">{{ today }}</p>
        <h2 class="page-title" data-testid="home-greeting">{{ greeting }}</h2>
        <p class="max-w-xl text-muted-foreground text-pretty">{{ summary }}</p>
      </header>

      <!-- What needs you: one strip, the number that is yours carries the highlighter. -->
      <section aria-label="At a glance" class="grid grid-cols-2 gap-px overflow-hidden rounded-xl border bg-border shadow-card sm:grid-cols-4" data-testid="home-glance">
        <RouterLink
          to="/my-tasks"
          class="group/glance flex flex-col gap-1 bg-card p-4 transition-colors outline-none hover:bg-accent/50 focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:ring-inset"
          data-testid="home-glance-mine"
        >
          <span class="flex items-center justify-between text-xs font-medium text-muted-foreground">
            Assigned to you
            <ArrowUpRight class="size-3.5 opacity-0 transition-opacity group-hover/glance:opacity-100 group-focus-visible/glance:opacity-100" aria-hidden="true" />
          </span>
          <span class="font-display text-3xl font-bold tabular-nums">
            <span :class="assigned ? 'rounded-md bg-highlight px-1.5 text-highlight-foreground box-decoration-clone' : ''">{{ assigned }}</span>
          </span>
        </RouterLink>
        <div class="flex flex-col gap-1 bg-card p-4" data-testid="home-glance-overdue">
          <span class="text-xs font-medium text-muted-foreground">Overdue</span>
          <span class="font-display text-3xl font-bold tabular-nums" :class="totals.overdue ? 'text-destructive' : ''">{{ totals.overdue }}</span>
        </div>
        <div class="flex flex-col gap-1 bg-card p-4">
          <span class="flex items-center gap-1.5 text-xs font-medium text-muted-foreground"><StatusGlyph category="Started" class="size-3" /> Open</span>
          <span class="font-display text-3xl font-bold tabular-nums">{{ totals.open }}</span>
        </div>
        <div class="flex flex-col gap-1 bg-card p-4">
          <span class="flex items-center gap-1.5 text-xs font-medium text-muted-foreground"><StatusGlyph category="Done" class="size-3" /> Done</span>
          <span class="font-display text-3xl font-bold tabular-nums">{{ totals.done }}</span>
        </div>
      </section>

      <section class="flex flex-col gap-4" aria-labelledby="home-boards-heading">
        <div class="flex items-end justify-between gap-4">
          <h2 id="home-boards-heading" class="flex items-baseline gap-2 text-xl font-semibold">
            Your boards <span class="count-pill self-center font-sans">{{ boards.length }}</span>
          </h2>
          <Button v-if="canCreate" variant="outline" size="sm" data-testid="home-create-board" @click="createOpen = true">
            <Plus /> Create board
          </Button>
        </div>
        <ul class="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          <li
            v-for="b in boards"
            :key="b.id"
            class="group/board relative flex flex-col gap-4 rounded-xl border bg-card p-5 shadow-card transition-[box-shadow,border-color,transform] duration-200 hover:-translate-y-0.5 hover:border-ring/40 hover:shadow-lift focus-within:ring-3 focus-within:ring-ring/80 motion-reduce:transition-none motion-reduce:hover:translate-y-0"
            :data-testid="`home-board-${b.prefix}`"
          >
            <div class="flex min-w-0 items-center gap-3">
              <BoardMark :prefix="b.prefix" class="size-9 rounded-lg text-xs" />
              <div class="grid min-w-0 flex-1 leading-tight">
                <!-- The whole card opens the board; the count links below sit above this one. -->
                <RouterLink :to="`/b/${b.prefix}`" class="truncate font-display text-base font-semibold outline-none after:absolute after:inset-0 after:content-['']">
                  {{ b.name }}
                </RouterLink>
                <span class="font-mono text-[11px] text-muted-foreground">{{ b.prefix }}</span>
              </div>
              <ArrowRight class="size-4 shrink-0 -translate-x-1 text-muted-foreground opacity-0 transition-[opacity,transform] duration-200 group-hover/board:translate-x-0 group-hover/board:opacity-100 motion-reduce:transition-none" aria-hidden="true" />
            </div>

            <div class="flex flex-col gap-2">
              <div class="flex items-baseline justify-between gap-2">
                <p class="flex flex-wrap items-center gap-x-1 text-sm text-muted-foreground" data-testid="home-board-counts">
                  <span class="font-medium text-foreground tabular-nums">{{ b.open }}</span> open ·
                  <span class="font-medium text-foreground tabular-nums">{{ b.done }}</span> done<template v-if="b.backlog"> ·
                    <span class="font-medium text-foreground tabular-nums">{{ b.backlog }}</span> in backlog</template>
                </p>
                <span class="shrink-0 font-mono text-[11px] text-muted-foreground tabular-nums" aria-hidden="true">{{ doneShare(b) }}%</span>
              </div>
              <div
                class="h-1.5 overflow-hidden rounded-full bg-lane ring-1 ring-border/60 ring-inset"
                role="img"
                :aria-label="`${doneShare(b)}% of open and done tickets are done`"
              >
                <div class="h-full rounded-full bg-status-done transition-[width] duration-500 motion-reduce:transition-none" :style="{ width: `${doneShare(b)}%` }" />
              </div>
            </div>

            <div class="relative z-10 mt-auto flex min-h-6 flex-wrap items-center gap-2 text-xs">
              <RouterLink
                v-if="b.mine"
                :to="{ path: `/b/${b.prefix}`, query: { assignee: 'me' } }"
                class="rounded-lg bg-highlight px-2.5 py-1 leading-snug font-semibold text-highlight-foreground outline-none hover:underline focus-visible:ring-3 focus-visible:ring-ring/80 dark:bg-highlight/15 dark:text-highlight"
                data-testid="home-board-mine"
              >
                {{ plural(b.mine, "open ticket") }} assigned to you
              </RouterLink>
              <RouterLink
                v-if="b.overdue"
                :to="{ path: `/b/${b.prefix}`, query: { due: 'overdue' } }"
                class="rounded-lg bg-destructive/10 px-2.5 py-1 leading-snug font-medium text-destructive outline-none hover:underline focus-visible:ring-3 focus-visible:ring-ring/80"
                data-testid="home-board-overdue"
              >
                {{ b.overdue }} overdue
              </RouterLink>
              <span v-if="!b.mine && !b.overdue" class="text-muted-foreground">Nothing waiting on you</span>
            </div>
          </li>
        </ul>
      </section>
    </template>
    <CreateBoardDialog v-if="canCreate" v-model:open="createOpen" />
  </div>
</template>
