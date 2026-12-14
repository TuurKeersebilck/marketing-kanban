<script setup lang="ts">
import type { HTMLAttributes } from "vue";
import { computed } from "vue";
import { cn } from "cn";

/** The workspace logo, or its initials on the highlighter. Callers size it through `class`. */
const props = defineProps<{ name: string; logoUrl: string | null; class?: HTMLAttributes["class"] }>();

const initials = computed(() =>
  props.name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((word) => word[0]?.toUpperCase() ?? "")
    .join(""),
);
</script>

<template>
  <img v-if="logoUrl" :src="logoUrl" :alt="`${name} logo`" :class="cn('size-8 shrink-0 rounded-lg object-contain', props.class)" />
  <div
    v-else
    :class="cn('bg-highlight text-highlight-foreground font-display flex size-8 shrink-0 items-center justify-center rounded-lg text-xs font-bold tracking-tight', props.class)"
    aria-hidden="true"
  >
    {{ initials }}
  </div>
</template>
