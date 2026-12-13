<script setup lang="ts">
import { ref } from "vue";
import { UserPlus, Users } from "@lucide/vue";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import AssigneeMenu from "@/components/tickets/AssigneeMenu.vue";
import LabelChips from "@/components/tickets/LabelChips.vue";
import TicketBadges from "@/components/tickets/TicketBadges.vue";
import TicketDueDate from "@/components/tickets/TicketDueDate.vue";
import TicketPriorityIcon from "@/components/tickets/TicketPriorityIcon.vue";
import TicketActionsMenu, { openOnContextMenu, type TicketAction } from "@/components/tickets/TicketActionsMenu.vue";
import type { Ticket, UserRef } from "@/services/tickets";

const props = defineProps<{
  ticket: Ticket;
  /** In a Done column: never overdue or due soon. */
  done?: boolean;
  /** The workspace's IANA zone, for "today". */
  timeZone?: string;
  /** Shows the quick assignee picker; without it the avatars are display only. */
  canAssign?: boolean;
  assignable?: UserRef[];
  /** Grouped by assignee, a ticket with several assignees shows in each of their lanes: say so. */
  inSeveralLanes?: boolean;
  /** Quick actions in the ⋯ menu (#145); none: no menu. */
  actions?: TicketAction[];
  /** One of those actions is running on this ticket. */
  busy?: boolean;
}>();
const emit = defineEmits<{
  open: [];
  toggleAssignee: [userId: string, assign: boolean];
  moveToBacklog: [];
  archive: [];
}>();

/** Right-click opens the ⋯ menu (`openOnContextMenu`). */
const menuOpen = ref(false);
function onContextMenu(event: MouseEvent) {
  if (props.actions?.length) openOnContextMenu(event, () => (menuOpen.value = true));
}
</script>

<template>
  <div
    class="group relative rounded-lg border bg-card text-sm shadow-xs transition-colors hover:border-ring has-[button:focus-visible]:border-ring"
    @contextmenu="onContextMenu"
  >
    <button
      type="button"
      class="flex w-full flex-col gap-1.5 rounded-lg p-2.5 pb-3 text-left focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
      :data-testid="`ticket-${ticket.key}`"
      @click="emit('open')"
    >
      <!-- Room on the right for the ⋯ button, which sits outside this button. -->
      <span :class="['flex items-center justify-between gap-2', actions?.length && 'pr-6']">
        <span class="flex items-center gap-1.5 font-mono text-xs text-muted-foreground">
          {{ ticket.key }}
          <span v-if="inSeveralLanes" title="Assigned to several people: shown in each of their lanes" data-testid="multi-lane-marker">
            <Users class="size-3.5" aria-hidden="true" />
            <span class="sr-only">(also in other lanes)</span>
          </span>
        </span>
        <TicketPriorityIcon :priority="ticket.priority" />
      </span>
      <span class="line-clamp-3 break-words pr-1">{{ ticket.title }}</span>
      <LabelChips :labels="ticket.labels" />
      <span class="flex min-h-6 flex-wrap items-center gap-x-2.5 gap-y-1 pr-16">
        <TicketDueDate :due-date="ticket.dueDate" :done="done" :time-zone="timeZone" />
        <TicketBadges :badges="ticket.badges" />
      </span>
    </button>
    <!-- Outside the card's button: a button can't hold another one. -->
    <div v-if="actions?.length" class="absolute top-1.5 right-1.5">
      <TicketActionsMenu
        v-model:open="menuOpen"
        :ticket-key="ticket.key"
        :actions="actions"
        :busy="busy"
        @move-to-backlog="emit('moveToBacklog')"
        @archive="emit('archive')"
      />
    </div>
    <div class="absolute right-2 bottom-2">
      <AssigneeMenu
        v-if="canAssign"
        :assignees="ticket.assignees"
        :options="assignable ?? []"
        @toggle="(id, on) => emit('toggleAssignee', id, on)"
      >
        <button
          type="button"
          class="flex items-center rounded-full focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
          :aria-label="`Assignees of ${ticket.key}`"
          data-testid="card-assignees"
        >
          <AssigneeAvatars v-if="ticket.assignees.length" :assignees="ticket.assignees" />
          <span
            v-else
            class="flex size-6 items-center justify-center rounded-full border border-dashed text-muted-foreground opacity-0 transition-opacity group-hover:opacity-100 focus-visible:opacity-100 [@media(hover:none)]:opacity-100"
          >
            <UserPlus class="size-3.5" aria-hidden="true" />
          </span>
        </button>
      </AssigneeMenu>
      <AssigneeAvatars v-else :assignees="ticket.assignees" />
    </div>
  </div>
</template>
