<script setup lang="ts">
import { ArrowRight, GripVertical, Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import LabelChips from "@/components/tickets/LabelChips.vue";
import TicketBadges from "@/components/tickets/TicketBadges.vue";
import TicketDueDate from "@/components/tickets/TicketDueDate.vue";
import TicketPriorityIcon from "@/components/tickets/TicketPriorityIcon.vue";
import type { Ticket } from "@/services/tickets";

defineProps<{
  ticket: Ticket;
  timeZone?: string;
  /** Shows the drag handle and "Move to board". */
  canMove: boolean;
  moving?: boolean;
}>();
defineEmits<{ open: []; moveToBoard: [] }>();
</script>

<template>
  <div class="flex items-center gap-1 rounded-lg border bg-card pr-2 text-sm shadow-xs" :data-testid="`backlog-${ticket.key}`">
    <span v-if="canMove" class="backlog-handle flex cursor-grab self-stretch items-center pl-1.5 text-muted-foreground" aria-hidden="true">
      <GripVertical class="size-4" />
    </span>
    <button
      type="button"
      class="flex min-w-0 flex-1 items-center gap-3 rounded-md px-2 py-2.5 text-left focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
      @click="$emit('open')"
    >
      <span class="w-16 shrink-0 font-mono text-xs text-muted-foreground">{{ ticket.key }}</span>
      <span class="min-w-0 flex-1 truncate">{{ ticket.title }}</span>
      <!-- Hidden on small screens by a wrapper: LabelChips' own display classes would fight these. -->
      <span class="hidden max-w-60 overflow-hidden md:block"><LabelChips :labels="ticket.labels" /></span>
      <span class="hidden md:block"><TicketBadges :badges="ticket.badges" /></span>
      <TicketDueDate :due-date="ticket.dueDate" :time-zone="timeZone" />
      <TicketPriorityIcon :priority="ticket.priority" />
      <AssigneeAvatars :assignees="ticket.assignees" />
    </button>
    <Button
      v-if="canMove"
      variant="ghost"
      size="sm"
      :disabled="moving"
      :aria-label="`Move ${ticket.key} to the board`"
      data-testid="move-to-board"
      @click="$emit('moveToBoard')"
    >
      <Loader2 v-if="moving" class="size-4 animate-spin" />
      <ArrowRight v-else class="size-4" />
      <span class="hidden sm:inline">Move to board</span>
    </Button>
  </div>
</template>
