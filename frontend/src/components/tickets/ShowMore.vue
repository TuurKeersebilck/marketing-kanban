<script setup lang="ts">
import { nextTick, useTemplateRef, type HTMLAttributes } from "vue";
import { cn } from "@/lib/utils";

/**
 * The end of the drawn part of a long list (`useGrowingList`), right after it. Scrolling adds the rest before this comes
 * into view. Pressing it goes on with the first new item, or the keyboard would be past all of them (the button is
 * below them, or gone).
 */
defineProps<{ hidden: number; what?: string; class?: HTMLAttributes["class"] }>();
const emit = defineEmits<{ more: [] }>();
const button = useTemplateRef("button");

async function show() {
  const before = button.value?.previousElementSibling;
  const last = before?.matches("ol") ? before.lastElementChild : before;
  emit("more");
  await nextTick();
  last?.nextElementSibling?.querySelector<HTMLElement>("button")?.focus();
}
</script>

<template>
  <button
    ref="button"
    type="button"
    :class="cn('mt-1.5 w-full shrink-0 rounded-lg py-2 text-center text-xs text-muted-foreground hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none', $props.class)"
    data-testid="show-more"
    @click="show"
  >
    Show more{{ what ? ` ${what}` : "" }} ({{ hidden }} not shown)
  </button>
</template>
