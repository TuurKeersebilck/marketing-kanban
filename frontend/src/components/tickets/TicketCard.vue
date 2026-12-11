<script setup lang="ts">
import TicketDueDate from "@/components/tickets/TicketDueDate.vue";
import TicketPriorityIcon from "@/components/tickets/TicketPriorityIcon.vue";
import type { Ticket } from "@/services/tickets";

defineProps<{
  ticket: Ticket;
  /** In a Done column: never overdue or due soon. */
  done?: boolean;
  /** The workspace's IANA zone, for "today". */
  timeZone?: string;
}>();
defineEmits<{ open: [] }>();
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
      <TicketPriorityIcon :priority="ticket.priority" />
    </span>
    <span class="line-clamp-3 break-words">{{ ticket.title }}</span>
    <TicketDueDate :due-date="ticket.dueDate" :done="done" :time-zone="timeZone" />
  </button>
</template>
