<script setup lang="ts">
import type { Component } from "vue";

/**
 * A page or list with nothing in it yet: a small drawn mark (the icon on a card, a highlighter stroke
 * behind it), a display headline, one line of why, and the action in the slot. In a flex column it takes
 * the space that is left and sits in the middle of it (#180).
 */
defineProps<{
  title: string;
  description?: string;
  icon?: Component;
}>();
</script>

<template>
  <div class="flex flex-1 flex-col items-center justify-center gap-4 px-6 py-16 text-center" data-testid="empty-state">
    <div v-if="icon" class="relative mb-2 size-14" aria-hidden="true">
      <span class="absolute inset-0 translate-x-2 translate-y-1.5 rotate-6 rounded-xl bg-highlight dark:bg-highlight/30" />
      <span class="absolute inset-0 flex -rotate-3 items-center justify-center rounded-xl border bg-card text-foreground shadow-card">
        <component :is="icon" class="size-6" stroke-width="1.75" />
      </span>
    </div>
    <div class="space-y-1.5">
      <h2 class="text-xl font-semibold tracking-tight text-balance">{{ title }}</h2>
      <p v-if="description" class="max-w-sm text-sm text-pretty text-muted-foreground">{{ description }}</p>
    </div>
    <div v-if="$slots.default" class="mt-1">
      <slot />
    </div>
  </div>
</template>
