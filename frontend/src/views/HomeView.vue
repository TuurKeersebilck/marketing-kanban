<script setup lang="ts">
import { KanbanSquare } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
</script>

<template>
  <EmptyState
    :icon="KanbanSquare"
    title="No boards yet"
    description="Boards you're a member of will show up in the sidebar. Ask a workspace admin to add you to one."
  />
</template>
