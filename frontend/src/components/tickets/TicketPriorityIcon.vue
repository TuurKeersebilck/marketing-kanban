<script setup lang="ts">
import { computed } from "vue";
import { ChevronDown, ChevronsUp, ChevronUp, OctagonAlert } from "@lucide/vue";
import type { TicketPriority } from "@/services/tickets";

const props = defineProps<{
  priority: TicketPriority | null;
  /** Where there is no room for the word (a month of the calendar); a screen reader still reads it. */
  iconOnly?: boolean;
}>();

/**
 * The icon carries the colour; the word stays quiet so it doesn't compete with the title. Urgent is the
 * exception: its word is red and bold too, it should stand out.
 */
const PRIORITY: Record<TicketPriority, { icon: typeof ChevronUp; iconClass: string; text: string }> = {
  Urgent: { icon: OctagonAlert, iconClass: "text-red-600 dark:text-red-400", text: "font-semibold text-red-700 dark:text-red-300" },
  High: { icon: ChevronsUp, iconClass: "text-orange-600 dark:text-orange-400", text: "font-medium text-muted-foreground" },
  Medium: { icon: ChevronUp, iconClass: "text-amber-600 dark:text-amber-400", text: "font-medium text-muted-foreground" },
  Low: { icon: ChevronDown, iconClass: "text-sky-600/80 dark:text-sky-400/80", text: "font-medium text-muted-foreground" },
};
const shown = computed(() => (props.priority ? PRIORITY[props.priority] : null));
</script>

<template>
  <!-- The word is shown, not only the icon: a hover hint is slow to appear and phones have none. -->
  <span v-if="shown" :class="['flex shrink-0 items-center gap-0.5 text-[11px] leading-4', shown.text]" data-testid="ticket-priority-icon">
    <component :is="shown.icon" :class="['size-3.5', shown.iconClass]" :stroke-width="2.25" aria-hidden="true" />
    <span :class="iconOnly && 'sr-only'">{{ priority }}</span><span class="sr-only"> priority</span>
  </span>
</template>
