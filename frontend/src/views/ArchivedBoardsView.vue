<script setup lang="ts">
import { storeToRefs } from "pinia";
import { Archive, KanbanSquare } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { useWorkspaceStore } from "@/stores/workspace";

const { archivedBoards, boardsLoaded } = storeToRefs(useWorkspaceStore());
</script>

<template>
  <div class="mx-auto flex w-full max-w-3xl flex-col gap-4 p-4 sm:p-6">
    <p class="text-sm text-muted-foreground">Archived boards are read-only. Open one to look at it, or to restore it.</p>
    <LoadingState v-if="!boardsLoaded" :rows="2" label="Loading boards" />
    <EmptyState v-else-if="archivedBoards.length === 0" :icon="Archive" title="No archived boards" />
    <ul v-else class="divide-y rounded-xl border" data-testid="archived-list">
      <li v-for="board in archivedBoards" :key="board.id">
        <RouterLink :to="`/b/${board.prefix}`" class="flex items-center gap-3 px-4 py-3 hover:bg-muted/50">
          <KanbanSquare class="size-4 text-muted-foreground" />
          <span class="font-medium">{{ board.name }}</span>
          <span class="font-mono text-xs text-muted-foreground">{{ board.prefix }}</span>
        </RouterLink>
      </li>
    </ul>
  </div>
</template>
