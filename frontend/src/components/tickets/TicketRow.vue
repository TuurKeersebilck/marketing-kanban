<script setup lang="ts">
import { ref } from "vue";
import { ArrowRight, GripVertical, Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import SelectBox from "@/components/tickets/SelectBox.vue";
import LabelChips from "@/components/tickets/LabelChips.vue";
import TicketBadges from "@/components/tickets/TicketBadges.vue";
import TicketDueDate from "@/components/tickets/TicketDueDate.vue";
import TicketPriorityIcon from "@/components/tickets/TicketPriorityIcon.vue";
import TicketActionsMenu, { openOnContextMenu, type TicketAction } from "@/components/tickets/TicketActionsMenu.vue";
import type { Ticket } from "@/services/tickets";

/** A ticket as a row: in the backlog, and in the board's list (#257). */
const props = defineProps<{
  ticket: Ticket;
  timeZone?: string;
  /** In a Done column: a due date that has passed is not overdue. */
  done?: boolean;
  /** In the backlog: shows the drag handle and "Move to board". */
  canMove?: boolean;
  /** Shows a box to change several tickets at once. */
  canSelect?: boolean;
  selected?: boolean;
  moving?: boolean;
  /** Quick actions in the ⋯ menu (#145); none: no menu. */
  actions?: TicketAction[];
  /** One of those actions is running on this ticket. */
  busy?: boolean;
}>();
const emit = defineEmits<{ open: []; select: [range: boolean]; moveToBoard: []; duplicate: []; archive: [] }>();

/** Right-click opens the ⋯ menu (`openOnContextMenu`). */
const menuOpen = ref(false);
function onContextMenu(event: MouseEvent) {
  if (props.actions?.length) openOnContextMenu(event, () => (menuOpen.value = true));
}
</script>

<template>
  <div
    :class="[
      'group flex items-center gap-1 pr-2 text-sm transition-colors',
      selected ? 'bg-highlight/15 hover:bg-highlight/20' : 'hover:bg-foreground/[0.025] dark:hover:bg-white/[0.03]',
    ]"
    @contextmenu="onContextMenu"
  >
    <!-- The list is the card, its rows are divided by rules. On a phone the
      details wrap under the title instead of squeezing it. -->
    <span
      v-if="canMove"
      class="backlog-handle flex cursor-grab items-center self-stretch select-none pl-2 text-muted-foreground/60 transition-colors group-hover:text-muted-foreground"
      aria-hidden="true"
    >
      <GripVertical class="size-4" />
    </span>
    <SelectBox
      v-if="canSelect"
      :class="canMove ? 'mx-1.5' : 'mr-1.5 ml-3'"
      :checked="!!selected"
      :label="`Select ${ticket.key}`"
      data-testid="select-ticket"
      @toggle="(range) => emit('select', range)"
    />
    <button
      type="button"
      :class="[
        'flex min-w-0 flex-1 flex-wrap items-center gap-x-3 gap-y-1.5 rounded-md py-3 text-left focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none sm:flex-nowrap',
        canMove || canSelect ? 'pr-2 pl-1' : 'px-3',
      ]"
      @click="emit('open')"
    >
      <span class="w-16 shrink-0 font-mono text-[11px] tracking-tight text-muted-foreground">{{ ticket.key }}</span>
      <span class="min-w-0 flex-1 truncate font-medium max-sm:basis-[calc(100%-4.75rem)]">{{ ticket.title }}</span>
      <span class="flex shrink-0 items-center gap-3 max-sm:w-full max-sm:pl-[4.75rem]">
        <!-- Hidden on small screens by a wrapper: LabelChips' own display classes would fight these. -->
        <span class="hidden max-w-60 overflow-hidden md:block"><LabelChips :labels="ticket.labels" /></span>
        <span class="hidden md:block"><TicketBadges :badges="ticket.badges" /></span>
        <TicketDueDate :due-date="ticket.dueDate" :done="done" :time-zone="timeZone" />
        <TicketPriorityIcon :priority="ticket.priority" />
        <AssigneeAvatars :assignees="ticket.assignees" />
      </span>
    </button>
    <Button
      v-if="canMove"
      variant="ghost"
      size="sm"
      class="text-muted-foreground hover:text-foreground"
      :disabled="moving || busy"
      :aria-label="`Move ${ticket.key} to the board`"
      data-testid="move-to-board"
      @click="emit('moveToBoard')"
    >
      <Loader2 v-if="moving" class="size-4 animate-spin" />
      <ArrowRight v-else class="size-4" />
      <span class="hidden sm:inline">Move to board</span>
    </Button>
    <TicketActionsMenu
      v-if="actions?.length"
      v-model:open="menuOpen"
      :ticket-key="ticket.key"
      :actions="actions"
      :busy="busy || moving"
      @duplicate="emit('duplicate')"
      @archive="emit('archive')"
    />
  </div>
</template>
