<script setup lang="ts">
import { VueDraggable, type SortableEvent } from "vue-draggable-plus";
import TicketCard from "@/components/tickets/TicketCard.vue";
import type { TicketAction } from "@/components/tickets/TicketActionsMenu.vue";
import { pointerDrag } from "@/composables/usePointerDrag";
import type { Ticket, UserRef } from "@/services/tickets";

/**
 * One drop target on the board: a column, or a column within an assignee lane. The parent owns the
 * lists (optimistic during a drag) and reads `data-column-id` and `data-lane-id` from the drop event.
 * `data-drop-list` lets the rest of its column hand drags to it (`useColumnDropZones`).
 */
const tickets = defineModel<Ticket[]>({ required: true });
defineProps<{
  columnId: string;
  laneId: string;
  done?: boolean;
  canMove: boolean;
  canAssign: boolean;
  assignable: UserRef[];
  timeZone?: string;
  /** Grouped by assignee: mark tickets that also show in other lanes. */
  byAssignee?: boolean;
  /** Quick actions on each card (#145), and the tickets with one running. */
  actions?: TicketAction[];
  busy?: ReadonlySet<string>;
}>();
const emit = defineEmits<{
  start: [];
  end: [event: SortableEvent];
  open: [ticket: Ticket];
  toggleAssignee: [ticket: Ticket, userId: string, assign: boolean];
  moveToBacklog: [ticket: Ticket];
  archive: [ticket: Ticket];
}>();
</script>

<template>
  <VueDraggable
    v-model="tickets"
    v-bind="pointerDrag"
    tag="ol"
    group="tickets"
    class="flex min-h-10 flex-col"
    :data-column-id="columnId"
    :data-lane-id="laneId"
    :disabled="!canMove"
    :animation="150"
    ghost-class="opacity-40"
    filter="[data-testid=card-assignees], [data-testid=card-actions], .quick-busy"
    :prevent-on-filter="false"
    :delay="150"
    :delay-on-touch-only="true"
    data-testid="column-tickets"
    :data-drop-list="canMove ? '' : undefined"
    @start="emit('start')"
    @end="(e: SortableEvent) => emit('end', e)"
  >
    <!-- Spacing as padding, not a gap: a card between two others must not have a dead strip around it. -->
    <!-- A card with a quick action running (#145) doesn't drag: its move would race that action. -->
    <li
      v-for="ticket in tickets"
      :key="ticket.id"
      :class="['pb-2 last:pb-0', busy?.has(ticket.id) && 'quick-busy']"
      :data-ticket-id="ticket.id"
    >
      <TicketCard
        :ticket="ticket"
        :done="done"
        :time-zone="timeZone"
        :can-assign="canAssign && !ticket.isArchived"
        :assignable="assignable"
        :in-several-lanes="byAssignee && ticket.assignees.length > 1"
        :actions="actions"
        :busy="busy?.has(ticket.id)"
        @open="emit('open', ticket)"
        @toggle-assignee="(id, on) => emit('toggleAssignee', ticket, id, on)"
        @move-to-backlog="emit('moveToBacklog', ticket)"
        @archive="emit('archive', ticket)"
      />
    </li>
  </VueDraggable>
</template>
