<script setup lang="ts">
import type { Component } from "vue";

defineProps<{
  title: string;
  description?: string;
  icon?: Component;
}>();
</script>

<template>
  <div class="flex flex-col items-center justify-center gap-3 px-6 py-16 text-center" data-testid="empty-state">
    <div v-if="icon" class="bg-muted text-muted-foreground flex size-10 items-center justify-center rounded-full">
      <component :is="icon" class="size-5" aria-hidden="true" />
    </div>
    <div class="space-y-1">
      <h2 class="text-sm font-medium">{{ title }}</h2>
      <p v-if="description" class="text-muted-foreground max-w-sm text-sm">{{ description }}</p>
    </div>
    <div v-if="$slots.default" class="mt-1">
      <slot />
    </div>
  </div>
</template>
