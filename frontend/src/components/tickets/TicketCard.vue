<script setup lang="ts">
import { computed } from "vue";
import { CalendarDays, ChevronDown, ChevronsUp, ChevronUp, OctagonAlert } from "@lucide/vue";
import { dueState, formatDueDate } from "@/lib/dueDates";
import type { Ticket, TicketPriority } from "@/services/tickets";

const props = defineProps<{
  ticket: Ticket;
  /** In a Done column: never overdue or due soon. */
  done?: boolean;
  /** The workspace's IANA zone, for "today". */
  timeZone?: string;
}>();
defineEmits<{ open: [] }>();

const due = computed(() => (props.ticket.dueDate ? formatDueDate(props.ticket.dueDate) : null));
const state = computed(() => dueState(props.ticket.dueDate, !!props.done, props.timeZone));

const PRIORITY: Record<TicketPriority, { icon: typeof ChevronUp; class: string }> = {
  Urgent: { icon: OctagonAlert, class: "text-red-600 dark:text-red-400" },
  High: { icon: ChevronsUp, class: "text-orange-600 dark:text-orange-400" },
  Medium: { icon: ChevronUp, class: "text-amber-600 dark:text-amber-400" },
  Low: { icon: ChevronDown, class: "text-sky-600 dark:text-sky-400" },
};
const priority = computed(() => (props.ticket.priority ? PRIORITY[props.ticket.priority] : null));
</script>

<template>
  <button
    type="button"
    class="flex w-full flex-col gap-1.5 rounded-lg border bg-card p-2.5 text-left text-sm shadow-xs transition-colors hover:border-ring focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
    :data-testid="`ticket-${ticket.key}`"
    @click="$emit('open')"
  >
    <span class="flex items-center justify-between gap-2">
      <span class="font-mono text-xs text-muted-foreground">{{ ticket.key }}</span>
      <span
        v-if="priority"
        :class="['flex items-center', priority.class]"
        :title="`${ticket.priority} priority`"
        data-testid="ticket-priority-icon"
      >
        <component :is="priority.icon" class="size-4" aria-hidden="true" />
        <span class="sr-only">{{ ticket.priority }} priority</span>
      </span>
    </span>
    <span class="line-clamp-3 break-words">{{ ticket.title }}</span>
    <span
      v-if="due"
      :class="[
        'flex w-fit items-center gap-1 rounded py-0.5 text-xs',
        state && 'px-1.5',
        state === 'overdue' && 'bg-red-100 text-red-700 dark:bg-red-950 dark:text-red-300',
        state === 'soon' && 'bg-amber-100 text-amber-800 dark:bg-amber-950 dark:text-amber-300',
        !state && 'text-muted-foreground',
      ]"
      :data-due="state ?? 'later'"
      data-testid="ticket-due-date"
    >
      <CalendarDays class="size-3.5" aria-hidden="true" />
      {{ due }}
      <span v-if="state === 'overdue'" class="sr-only">(overdue)</span>
      <span v-else-if="state === 'soon'" class="sr-only">(due soon)</span>
    </span>
  </button>
</template>
