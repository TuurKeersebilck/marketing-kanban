<script setup lang="ts">
import { computed } from "vue";
import { AlignLeft, MessageSquare, Paperclip, SquareCheck } from "@lucide/vue";
import type { TicketBadges } from "@/services/tickets";

/**
 * What is inside a ticket, on its card (#88): a description, checklist progress, comments and files.
 * Each only when there is something; a tooltip and screen-reader text say what the number is.
 */
const props = defineProps<{ badges?: TicketBadges }>();

const items = computed(() => {
  const b = props.badges;
  if (!b) return [];
  const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? "" : "s"}`;
  return [
    b.hasDescription && { key: "description", icon: AlignLeft, text: "", label: "Has a description" },
    b.checklistTotal > 0 && {
      key: "checklist",
      icon: SquareCheck,
      text: `${b.checklistDone}/${b.checklistTotal}`,
      label: `Checklist: ${b.checklistDone} of ${b.checklistTotal} done`,
      complete: b.checklistDone === b.checklistTotal,
    },
    b.comments > 0 && { key: "comments", icon: MessageSquare, text: String(b.comments), label: plural(b.comments, "comment") },
    b.attachments > 0 && { key: "attachments", icon: Paperclip, text: String(b.attachments), label: plural(b.attachments, "file") },
  ].filter((i) => !!i);
});
</script>

<template>
  <span v-if="items.length" class="flex items-center gap-2 text-[11px] leading-4 font-medium text-muted-foreground tabular-nums" data-testid="ticket-badges">
    <span
      v-for="item in items"
      :key="item.key"
      class="flex h-5 items-center gap-0.5"
      :class="item.complete && 'rounded-md bg-emerald-500/15 px-1.5 text-emerald-700 dark:text-emerald-400'"
      :title="item.label"
      :data-testid="`badge-${item.key}`"
    >
      <component :is="item.icon" class="size-3.5" aria-hidden="true" />
      <span v-if="item.text" aria-hidden="true">{{ item.text }}</span>
      <span class="sr-only">{{ item.label }}</span>
    </span>
  </span>
</template>
