<script setup lang="ts">
import type { HTMLAttributes } from "vue";
import { computed } from "vue";
import { cn } from "cn";
import { swatchClass } from "@/lib/swatch";

/** A board's monogram: the first two letters of its prefix on the board's own colour. Decorative. */
const props = defineProps<{ prefix: string; class?: HTMLAttributes["class"] }>();
const letters = computed(() => props.prefix.slice(0, 2).toUpperCase());
</script>

<template>
  <span
    :class="cn('inline-flex size-6 shrink-0 items-center justify-center rounded-md font-mono text-[10px] leading-none font-semibold tracking-tight', swatchClass(prefix), props.class)"
    aria-hidden="true"
    data-testid="board-mark"
  >{{ letters }}</span>
</template>
