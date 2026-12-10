<script setup lang="ts">
import { Settings } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
</script>

<template>
  <EmptyState :icon="Settings" title="Settings" description="Workspace and profile settings will live here." />
</template>
