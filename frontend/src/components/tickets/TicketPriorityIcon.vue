<script setup lang="ts">
import { computed } from "vue";
import { ChevronDown, ChevronsUp, ChevronUp, OctagonAlert } from "@lucide/vue";
import type { TicketPriority } from "@/services/tickets";

const props = defineProps<{ priority: TicketPriority | null }>();

const PRIORITY: Record<TicketPriority, { icon: typeof ChevronUp; class: string }> = {
  Urgent: { icon: OctagonAlert, class: "text-red-600 dark:text-red-400" },
  High: { icon: ChevronsUp, class: "text-orange-600 dark:text-orange-400" },
  Medium: { icon: ChevronUp, class: "text-amber-600 dark:text-amber-400" },
  Low: { icon: ChevronDown, class: "text-sky-600 dark:text-sky-400" },
};
const shown = computed(() => (props.priority ? PRIORITY[props.priority] : null));
</script>

<template>
  <span v-if="shown" :class="['flex items-center', shown.class]" :title="`${priority} priority`" data-testid="ticket-priority-icon">
    <component :is="shown.icon" class="size-4" aria-hidden="true" />
    <span class="sr-only">{{ priority }} priority</span>
  </span>
</template>
