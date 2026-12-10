<script setup lang="ts">
import { SearchX } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import { Button } from "@/components/ui/button";
</script>

<template>
  <EmptyState :icon="SearchX" title="Page not found" description="This page doesn't exist or you don't have access to it.">
    <Button as-child variant="outline" size="sm"><RouterLink to="/">Go to home</RouterLink></Button>
  </EmptyState>
</template>
