<script setup lang="ts">
import { storeToRefs } from "pinia";
import { Archive, ChevronRight } from "@lucide/vue";
import BoardMark from "@/components/common/BoardMark.vue";
import EmptyState from "@/components/common/EmptyState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { useWorkspaceStore } from "@/stores/workspace";

const { archivedBoards, boardsLoaded } = storeToRefs(useWorkspaceStore());
</script>

<template>
  <div class="page-container gap-4">
    <p class="text-sm text-muted-foreground">Archived boards are read-only. Open one to look at it or restore it; a Workspace Admin can delete one for good in its settings.</p>
    <LoadingState v-if="!boardsLoaded" :rows="2" label="Loading boards" />
    <EmptyState v-else-if="archivedBoards.length === 0" :icon="Archive" title="No archived boards" />
    <!-- One card of rows: each board by its monogram, name and prefix. -->
    <ul
      v-else
      class="list-card"
      data-testid="archived-list"
    >
      <li v-for="board in archivedBoards" :key="board.id">
        <RouterLink
          :to="`/b/${board.prefix}`"
          class="group flex items-center gap-3 px-4 py-3 transition-colors hover:bg-foreground/2.5 focus-visible:bg-foreground/4 focus-visible:outline-none dark:hover:bg-white/3"
        >
          <BoardMark :prefix="board.prefix" class="size-7 grayscale-[0.6]" />
          <span class="min-w-0 truncate font-medium">{{ board.name }}</span>
          <span class="font-mono text-xs text-muted-foreground">{{ board.prefix }}</span>
          <ChevronRight class="ml-auto size-4 text-muted-foreground opacity-0 transition-opacity group-hover:opacity-100 group-focus-visible:opacity-100" aria-hidden="true" />
        </RouterLink>
      </li>
    </ul>
  </div>
</template>
