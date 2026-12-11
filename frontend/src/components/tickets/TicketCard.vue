<script setup lang="ts">
import { computed } from "vue";
import { CalendarDays } from "@lucide/vue";
import type { Ticket } from "@/services/tickets";

const props = defineProps<{ ticket: Ticket }>();
defineEmits<{ open: [] }>();

/** "15 Jan": a calendar date, so it is formatted as one, never shifted by the browser's timezone. */
const due = computed(() => {
  if (!props.ticket.dueDate) return null;
  const [y, m, d] = props.ticket.dueDate.split("-").map(Number);
  return new Date(Date.UTC(y!, m! - 1, d!)).toLocaleDateString(undefined, { day: "numeric", month: "short", timeZone: "UTC" });
});
</script>

<template>
  <button
    type="button"
    class="flex w-full flex-col gap-1.5 rounded-lg border bg-card p-2.5 text-left text-sm shadow-xs transition-colors hover:border-ring focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
    :data-testid="`ticket-${ticket.key}`"
    @click="$emit('open')"
  >
    <span class="font-mono text-xs text-muted-foreground">{{ ticket.key }}</span>
    <span class="line-clamp-3 break-words">{{ ticket.title }}</span>
    <span v-if="due || ticket.priority" class="flex items-center gap-2 text-xs text-muted-foreground">
      <span v-if="due" class="flex items-center gap-1"><CalendarDays class="size-3.5" /> {{ due }}</span>
      <span v-if="ticket.priority" class="rounded bg-muted px-1.5 py-0.5">{{ ticket.priority }}</span>
    </span>
  </button>
</template>
