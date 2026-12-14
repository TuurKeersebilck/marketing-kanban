<script setup lang="ts">
import { Skeleton } from "@/components/ui/skeleton";

/** Placeholders shaped like what is coming: list rows (default) or a grid of cards. */
withDefaults(defineProps<{ rows?: number; label?: string; variant?: "rows" | "cards" }>(), {
  rows: 3,
  label: "Loading",
  variant: "rows",
});
</script>

<template>
  <div
    v-if="variant === 'cards'"
    class="grid gap-4 py-2 sm:grid-cols-2 lg:grid-cols-3"
    role="status"
    aria-busy="true"
    :aria-label="label"
    data-testid="loading-state"
  >
    <Skeleton v-for="i in rows" :key="i" class="h-40 rounded-xl bg-foreground/[0.06]" />
  </div>
  <div v-else class="space-y-2 p-6" role="status" aria-busy="true" :aria-label="label" data-testid="loading-state">
    <Skeleton
      v-for="i in rows"
      :key="i"
      class="h-11 rounded-lg bg-foreground/[0.06]"
      :style="{ width: `${100 - ((i - 1) % 3) * 12}%` }"
    />
  </div>
</template>
