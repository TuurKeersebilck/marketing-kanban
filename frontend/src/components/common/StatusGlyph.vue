<script setup lang="ts">
import type { HTMLAttributes } from "vue";
import { cn } from "cn";
import type { ColumnCategory } from "@/services/boards";

/**
 * A column category as a shape and a colour: a small ticket square that fills up as the work moves on.
 * Dashed outline (Backlog), outline (Unstarted), half filled from the bottom (Started), filled with a tick
 * (Done). The shape carries the meaning, so it reads without colour too. Decorative: the column or status
 * name is always next to it.
 */
const props = defineProps<{ category: ColumnCategory; class?: HTMLAttributes["class"] }>();
</script>

<template>
  <svg
    viewBox="0 0 16 16"
    :class="cn('size-3.5 shrink-0', {
      'text-status-unstarted': category === 'Backlog' || category === 'Unstarted',
      'text-status-started': category === 'Started',
      'text-status-done': category === 'Done',
    }, props.class)"
    aria-hidden="true"
    :data-category="category"
  >
    <rect v-if="category === 'Backlog'" x="2.25" y="2.25" width="11.5" height="11.5" rx="3.25" fill="none" stroke="currentColor" stroke-width="1.5" stroke-dasharray="2.6 2.1" />
    <rect v-else-if="category === 'Unstarted'" x="2.25" y="2.25" width="11.5" height="11.5" rx="3.25" fill="none" stroke="currentColor" stroke-width="1.5" />
    <template v-else-if="category === 'Started'">
      <rect x="2.25" y="2.25" width="11.5" height="11.5" rx="3.25" fill="none" stroke="currentColor" stroke-width="1.5" />
      <path d="M4.5 8.25h7v2.25a1.5 1.5 0 0 1 -1.5 1.5h-4a1.5 1.5 0 0 1 -1.5 -1.5z" fill="currentColor" />
    </template>
    <template v-else>
      <rect x="1.5" y="1.5" width="13" height="13" rx="3.75" fill="currentColor" />
      <path d="M5 8.2l2 2 4-4.2" fill="none" stroke="var(--color-card)" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" />
    </template>
  </svg>
</template>
