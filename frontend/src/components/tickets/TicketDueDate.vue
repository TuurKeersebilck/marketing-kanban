<script setup lang="ts">
import { computed } from "vue";
import { CalendarDays } from "@lucide/vue";
import { dueState, formatDueDate } from "@/lib/dueDates";

const props = defineProps<{
  dueDate: string | null;
  /** In a Done column: never overdue or due soon. */
  done?: boolean;
  /** The workspace's IANA zone, for "today". */
  timeZone?: string;
}>();

const state = computed(() => dueState(props.dueDate, !!props.done, props.timeZone));
</script>

<template>
  <span
    v-if="dueDate"
    :class="[
      'flex w-fit shrink-0 items-center gap-1 rounded py-0.5 text-xs',
      state && 'px-1.5',
      state === 'overdue' && 'bg-red-100 text-red-700 dark:bg-red-950 dark:text-red-300',
      state === 'soon' && 'bg-amber-100 text-amber-800 dark:bg-amber-950 dark:text-amber-300',
      !state && 'text-muted-foreground',
    ]"
    :data-due="state ?? 'later'"
    data-testid="ticket-due-date"
  >
    <CalendarDays class="size-3.5" aria-hidden="true" />
    {{ formatDueDate(dueDate) }}
    <span v-if="state === 'overdue'" class="sr-only">(overdue)</span>
    <span v-else-if="state === 'soon'" class="sr-only">(due soon)</span>
  </span>
</template>
