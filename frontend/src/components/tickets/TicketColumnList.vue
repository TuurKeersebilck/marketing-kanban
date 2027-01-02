<script setup lang="ts">
import { useTemplateRef } from "vue";
import { VueDraggable, type SortableEvent } from "vue-draggable-plus";
import TicketCard from "@/components/tickets/TicketCard.vue";
import type { TicketAction } from "@/components/tickets/TicketActionsMenu.vue";
import ShowMore from "@/components/tickets/ShowMore.vue";
import { useGrowingList } from "@/composables/useGrowingList";
import { pointerDrag } from "@/composables/usePointerDrag";
import type { Ticket, UserRef } from "@/services/tickets";

/**
 * One drop target on the board: a column, or a column within an assignee lane. The parent owns the
 * lists (optimistic during a drag) and reads `data-column-id` and `data-lane-id` from the drop event.
 * `data-drop-list` lets the rest of its column hand drags to it (`useColumnDropZones`), and `data-undrawn`
 * says that its last card isn't the column's last.
 */
const tickets = defineModel<Ticket[]>({ required: true });
const props = defineProps<{
  columnId: string;
  laneId: string;
  done?: boolean;
  canMove: boolean;
  canAssign: boolean;
  assignable: UserRef[];
  timeZone?: string;
  /** Grouped by assignee: mark tickets that also show in other lanes. */
  byAssignee?: boolean;
  /** The column's add button shows the empty state (ColumnAddTicket `empty`): no dashed slot of its own. */
  noEmptySlot?: boolean;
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
  duplicate: [ticket: Ticket];
  archive: [ticket: Ticket];
}>();

/** Cards are heavy to draw (#269): about a screen of them, or a few at a time per cell, with many cells on the page at once. */
const part = props.byAssignee ? 5 : 20;
const end = useTemplateRef<InstanceType<typeof ShowMore>>("end");
const { shown, hidden, more } = useGrowingList(tickets, () => end.value?.$el ?? null, { first: part, step: part });
</script>

<template>
  <VueDraggable
    v-model="shown"
    v-bind="pointerDrag"
    tag="ol"
    group="tickets"
    :class="[
      'flex min-h-10 flex-col rounded-xl',
      !byAssignee && noEmptySlot && '[&:not(:has(>li))]:min-h-0',
      !byAssignee && !noEmptySlot && '[&:not(:has(>li))]:min-h-16 [&:not(:has(>li))]:border-2 [&:not(:has(>li))]:border-dashed [&:not(:has(>li))]:border-foreground/[0.07] dark:[&:not(:has(>li))]:border-white/[0.06]',
    ]"
    :data-column-id="columnId"
    :data-lane-id="laneId"
    :disabled="!canMove"
    :animation="150"
    ghost-class="ticket-drop-slot"
    filter="[data-testid=card-assignees], [data-testid=card-actions], .quick-busy"
    :prevent-on-filter="false"
    :delay="150"
    :delay-on-touch-only="true"
    data-testid="column-tickets"
    :data-drop-list="canMove ? '' : undefined"
    :data-undrawn="hidden ? '' : undefined"
    @start="emit('start')"
    @end="(e: SortableEvent) => emit('end', e)"
  >
    <!-- An empty column shows a dashed slot: the drop target, sized like a short card (not in assignee lanes, where most cells are empty). -->
    <!-- Spacing as padding, not a gap: a card between two others must not have a dead strip around it. -->
    <!-- A card with a quick action running (#145) doesn't drag: its move would race that action. -->
    <li
      v-for="ticket in shown"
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
        @duplicate="emit('duplicate', ticket)"
        @archive="emit('archive', ticket)"
      />
    </li>
  </VueDraggable>
  <ShowMore v-if="hidden" ref="end" :hidden="hidden" @more="more" />
</template>

<style scoped>
/* Where a dragged card will land: a dashed slot the card's size, instead of a faded copy of it.
   SortableJS puts this class on the card's own <li> while its copy follows the pointer. */
.ticket-drop-slot {
  position: relative;
}
.ticket-drop-slot > * {
  visibility: hidden;
}
.ticket-drop-slot::after {
  content: "";
  position: absolute;
  inset: 0 0 0.5rem;
  border-radius: 0.75rem;
  border: 2px dashed color-mix(in oklab, var(--color-foreground) 16%, transparent);
  background: color-mix(in oklab, var(--color-foreground) 3%, transparent);
}
.ticket-drop-slot:last-child::after {
  bottom: 0;
}
</style>
