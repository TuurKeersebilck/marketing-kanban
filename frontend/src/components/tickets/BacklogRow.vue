<script setup lang="ts">
import { ref } from "vue";
import { ArrowRight, GripVertical, Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import LabelChips from "@/components/tickets/LabelChips.vue";
import TicketBadges from "@/components/tickets/TicketBadges.vue";
import TicketDueDate from "@/components/tickets/TicketDueDate.vue";
import TicketPriorityIcon from "@/components/tickets/TicketPriorityIcon.vue";
import TicketActionsMenu, { openOnContextMenu } from "@/components/tickets/TicketActionsMenu.vue";
import type { Ticket } from "@/services/tickets";

const props = defineProps<{
  ticket: Ticket;
  timeZone?: string;
  /** Shows the drag handle, "Move to board" and the ⋯ menu with Archive (#145). */
  canMove: boolean;
  moving?: boolean;
  /** An archive from the ⋯ menu is running. */
  archiving?: boolean;
}>();
const emit = defineEmits<{ open: []; moveToBoard: []; archive: [] }>();

/** Right-click opens the ⋯ menu (`openOnContextMenu`). */
const menuOpen = ref(false);
function onContextMenu(event: MouseEvent) {
  if (props.canMove) openOnContextMenu(event, () => (menuOpen.value = true));
}
</script>

<template>
  <div
    class="group flex items-center gap-1 rounded-lg border bg-card pr-2 text-sm shadow-xs"
    :data-testid="`backlog-${ticket.key}`"
    @contextmenu="onContextMenu"
  >
    <span v-if="canMove" class="backlog-handle flex cursor-grab self-stretch items-center pl-1.5 text-muted-foreground" aria-hidden="true">
      <GripVertical class="size-4" />
    </span>
    <button
      type="button"
      class="flex min-w-0 flex-1 items-center gap-3 rounded-md px-2 py-2.5 text-left focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
      @click="emit('open')"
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
      :disabled="moving || archiving"
      :aria-label="`Move ${ticket.key} to the board`"
      data-testid="move-to-board"
      @click="emit('moveToBoard')"
    >
      <Loader2 v-if="moving" class="size-4 animate-spin" />
      <ArrowRight v-else class="size-4" />
      <span class="hidden sm:inline">Move to board</span>
    </Button>
    <TicketActionsMenu
      v-if="canMove"
      v-model:open="menuOpen"
      :ticket-key="ticket.key"
      :actions="['archive']"
      :busy="archiving || moving"
      @archive="emit('archive')"
    />
  </div>
</template>
