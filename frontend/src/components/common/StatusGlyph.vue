<script setup lang="ts">
import type { HTMLAttributes } from "vue";
import { cn } from "cn";
import type { ColumnCategory } from "@/services/boards";

/**
 * A column category as a shape and a colour: an open ring (Backlog dashed, Unstarted solid), a half-filled
 * ring (Started) and a filled check (Done). The shape carries the meaning, so it reads without colour too.
 * Decorative: the column or status name is always next to it.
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
    <circle v-if="category === 'Backlog'" cx="8" cy="8" r="6" fill="none" stroke="currentColor" stroke-width="1.75" stroke-dasharray="2.4 2.2" />
    <circle v-else-if="category === 'Unstarted'" cx="8" cy="8" r="6" fill="none" stroke="currentColor" stroke-width="1.75" />
    <template v-else-if="category === 'Started'">
      <circle cx="8" cy="8" r="6" fill="none" stroke="currentColor" stroke-width="1.75" />
      <path d="M8 4.5a3.5 3.5 0 0 1 0 7z" fill="currentColor" />
    </template>
    <template v-else>
      <circle cx="8" cy="8" r="7" fill="currentColor" />
      <path d="M5 8.2l2 2 4-4.2" fill="none" stroke="var(--color-card)" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" />
    </template>
  </svg>
</template>
