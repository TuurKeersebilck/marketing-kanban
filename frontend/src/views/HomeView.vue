<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import { storeToRefs } from "pinia";
import { useEventListener } from "@vueuse/core";
import { KanbanSquare, Plus } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import CreateBoardDialog from "@/components/boards/CreateBoardDialog.vue";
import { Button } from "@/components/ui/button";
import { toApiError } from "@/lib/apiError";
import { boardService, type BoardOverview } from "@/services/boards";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";

/**
 * Home (business-rules#Home, #86): the boards you can open, with what is on them. The counts link to
 * the board with the matching filter, so they agree with what the board then shows.
 */
const auth = useAuthStore();
const { boards: sidebarBoards } = storeToRefs(useWorkspaceStore());
const boards = ref<BoardOverview[]>([]);
const loading = ref(true);
const loaded = ref(false);
const failed = ref<string | null>(null);
const createOpen = ref(false);
const canCreate = computed(() => auth.can("BoardCreate"));

let latest = 0;
async function load() {
  const mine = ++latest;
  loading.value = true;
  try {
    const result = await boardService.overview();
    if (mine !== latest) return;
    boards.value = result;
    failed.value = null;
    loaded.value = true;
  } catch (err) {
    if (mine === latest) failed.value = toApiError(err).message;
  } finally {
    if (mine === latest) loading.value = false;
  }
}

onMounted(load);
// A board created, renamed, archived or restored elsewhere in the app (the sidebar list follows those).
watch(sidebarBoards, () => loaded.value && void load());
// Coming back to the tab: others may have moved tickets meanwhile.
useEventListener(document, "visibilitychange", () => {
  if (document.visibilityState === "visible" && loaded.value) void load();
});

const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? "" : "s"}`;
</script>

<template>
  <div class="mx-auto flex w-full max-w-5xl flex-col gap-6 px-4 py-6 sm:px-6" data-testid="home">
    <LoadingState v-if="loading && !loaded" />
    <ErrorState v-else-if="failed && !loaded" :message="failed" @retry="load" />
    <template v-else-if="!boards.length">
      <EmptyState
        v-if="canCreate"
        :icon="KanbanSquare"
        title="No boards yet"
        description="A board holds the tickets for one team or stream of work. Create one to start adding tickets."
        data-testid="home-empty-create"
      >
        <Button data-testid="home-create-board" @click="createOpen = true"><Plus /> Create board</Button>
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
      <div class="flex items-center justify-between gap-4">
        <h2 class="text-lg font-semibold">Your boards</h2>
        <Button v-if="canCreate" variant="outline" size="sm" data-testid="home-create-board" @click="createOpen = true">
          <Plus /> Create board
        </Button>
      </div>
      <ul class="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        <li
          v-for="b in boards"
          :key="b.id"
          class="relative flex flex-col gap-3 rounded-xl border bg-card p-4 transition-colors hover:bg-accent/40 focus-within:ring-2 focus-within:ring-ring"
          :data-testid="`home-board-${b.prefix}`"
        >
          <div class="flex min-w-0 items-baseline justify-between gap-2">
            <!-- The whole card opens the board; the count links below sit above this one. -->
            <RouterLink :to="`/b/${b.prefix}`" class="truncate font-medium outline-none after:absolute after:inset-0 after:content-['']">
              {{ b.name }}
            </RouterLink>
            <span class="shrink-0 font-mono text-xs text-muted-foreground">{{ b.prefix }}</span>
          </div>
          <p class="text-sm text-muted-foreground" data-testid="home-board-counts">
            {{ b.open }} open · {{ b.done }} done<template v-if="b.backlog"> · {{ b.backlog }} in backlog</template>
          </p>
          <div v-if="b.mine || b.overdue" class="relative z-10 flex flex-wrap gap-2 text-xs">
            <RouterLink
              v-if="b.mine"
              :to="{ path: `/b/${b.prefix}`, query: { assignee: 'me' } }"
              class="rounded-full bg-muted px-2 py-0.5 hover:underline"
              data-testid="home-board-mine"
            >
              {{ plural(b.mine, "open ticket") }} assigned to you
            </RouterLink>
            <RouterLink
              v-if="b.overdue"
              :to="{ path: `/b/${b.prefix}`, query: { due: 'overdue' } }"
              class="rounded-full bg-destructive/10 px-2 py-0.5 text-destructive hover:underline"
              data-testid="home-board-overdue"
            >
              {{ b.overdue }} overdue
            </RouterLink>
          </div>
        </li>
      </ul>
    </template>
    <CreateBoardDialog v-if="canCreate" v-model:open="createOpen" />
  </div>
</template>
