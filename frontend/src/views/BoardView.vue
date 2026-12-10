<script setup lang="ts">
import { computed } from "vue";
import { useRoute } from "vue-router";
import { Archive, Loader2, Settings, SearchX } from "@lucide/vue";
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

const route = useRoute();
const toast = useAppToast();
const prefix = computed(() => String(route.params.prefix ?? ""));
const { board, loading, notFound, error, load, apply, can, title } = useBoard(prefix);
usePageTitle(title);

/** The board view shows every column except the Backlog (that is the Backlog tab, #18). */
const boardColumns = computed(() => board.value?.columns.filter((c) => c.category !== "Backlog") ?? []);
const showSettings = computed(() => can("BoardManage") || can("BoardManageMembers"));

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

      <!-- Columns only for now: tickets and drag-and-drop arrive with #15 and #17. -->
      <div class="flex min-h-0 flex-1 gap-3 overflow-x-auto p-4 sm:px-6" data-testid="board-columns">
        <section
          v-for="column in boardColumns"
          :key="column.id"
          class="flex w-72 shrink-0 flex-col rounded-xl bg-muted/50 p-3"
        >
          <h3 class="mb-2 text-sm font-medium">{{ column.name }}</h3>
          <p class="py-6 text-center text-xs text-muted-foreground">No tickets</p>
        </section>
      </div>
    </template>
  </div>
</template>
