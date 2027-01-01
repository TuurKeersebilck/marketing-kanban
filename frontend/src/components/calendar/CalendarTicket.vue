<script setup lang="ts">
import { computed } from "vue";
import type { RouteLocationRaw } from "vue-router";
import BoardMark from "@/components/common/BoardMark.vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import TicketPriorityIcon from "@/components/tickets/TicketPriorityIcon.vue";
import type { Ticket } from "@/services/tickets";

/**
 * A ticket on the calendar (#256): one `line` in a month, a small `card` in a week, or a `row` in a list of one day. A link,
 * so it also opens in a new tab. Overdue and done look like on the board: red, and the green tick.
 */
const props = defineProps<{
  ticket: Ticket;
  variant: "line" | "card" | "row";
  to: RouteLocationRaw;
  done: boolean;
  overdue: boolean;
  /** On the calendar of all boards: whose ticket it is. */
  board?: { name: string; prefix: string };
}>();

const hint = computed(() => [props.ticket.key, props.ticket.title, props.board && `(${props.board.name})`].filter(Boolean).join(" "));
</script>

<template>
  <RouterLink
    :to="to"
    :title="variant === 'line' ? hint : undefined"
    draggable="false"
    :class="[
      'select-none focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none',
      variant === 'line' && ['flex min-w-0 items-start gap-1 rounded-md px-1 py-1 text-xs leading-4 transition-colors @[8.5rem]:px-1.5',
        overdue ? 'bg-red-500/12 text-red-700 hover:bg-red-500/20 dark:bg-red-400/15 dark:text-red-300 dark:hover:bg-red-400/25'
        : 'bg-foreground/[0.05] hover:bg-foreground/10 dark:bg-white/[0.07] dark:hover:bg-white/[0.13]'],
      variant === 'card' && 'flex min-w-0 flex-col gap-1.5 rounded-xl bg-card p-2 shadow-card @[8rem]:p-2.5 ring-1 ring-foreground/[0.04] transition-shadow hover:shadow-lift motion-reduce:transition-none dark:ring-white/[0.06]',
      variant === 'row' && 'flex min-w-0 items-start gap-3 rounded-md px-4 py-3 transition-colors hover:bg-foreground/[0.025] dark:hover:bg-white/[0.03]',
    ]"
    :data-testid="`calendar-${ticket.key}`"
    :data-overdue="overdue || undefined"
    :data-done="done || undefined"
    @dragstart.prevent
  >
    <template v-if="variant === 'line'">
      <BoardMark v-if="board" :prefix="board.prefix" class="size-4 rounded-[4px] text-[7px]" />
      <StatusGlyph v-if="done" category="Done" class="my-0.5 size-3" />
      <!-- On a narrow day a board's mark and this leave no room for a word of the title. The most urgent is on top anyway. -->
      <TicketPriorityIcon v-else :priority="ticket.priority" icon-only :class="board && 'hidden @[8.5rem]:flex'" />
      <span :class="['line-clamp-2 min-w-0 flex-1 font-medium break-words', done && 'text-muted-foreground']">{{ ticket.title }}</span>
      <!-- Only where the day is wide enough to leave room for the title. -->
      <AssigneeAvatars :assignees="ticket.assignees" :max="2" class="-my-0.5 hidden @[8.5rem]:flex [&>span]:size-5 [&_[data-slot=avatar]]:size-5 [&_[data-slot=avatar]]:text-[8px]" />
    </template>

    <template v-else-if="variant === 'card'">
      <span class="flex flex-wrap items-center gap-x-1.5 gap-y-1">
        <BoardMark v-if="board" :prefix="board.prefix" class="size-4 rounded-[4px] text-[7px]" />
        <!-- On a narrow day only what the title doesn't say, so this stays one line. -->
        <span :class="['font-mono text-[11px] leading-4 tracking-tight text-muted-foreground', (board || ticket.priority) && 'hidden @[8rem]:inline']">{{ ticket.key }}</span>
        <TicketPriorityIcon :priority="ticket.priority" :icon-only="!!board" />
      </span>
      <span :class="['line-clamp-4 text-[0.8125rem] leading-snug font-medium break-words', done && 'text-muted-foreground']">{{ ticket.title }}</span>
      <span v-if="overdue || done || ticket.assignees.length" class="flex flex-wrap items-center gap-1.5">
        <span v-if="overdue" class="rounded-md bg-red-500/12 px-1.5 text-[11px] leading-5 font-medium text-red-700 dark:bg-red-400/15 dark:text-red-300">Overdue</span>
        <span v-else-if="done" class="flex items-center gap-1 text-[11px] leading-5 font-medium text-muted-foreground"><StatusGlyph category="Done" class="size-3" /> Done</span>
        <AssigneeAvatars :assignees="ticket.assignees" class="ml-auto" />
      </span>
    </template>

    <template v-else>
      <span class="min-w-0 flex-1">
        <span :class="['block text-sm font-medium break-words', done && 'text-muted-foreground']">{{ ticket.title }}</span>
        <span class="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-muted-foreground">
          <span class="font-mono text-[11px]">{{ ticket.key }}</span>
          <span v-if="board" class="flex min-w-0 items-center gap-1.5">
            <BoardMark :prefix="board.prefix" class="size-4 rounded-[4px] text-[7px]" />
            <span class="truncate">{{ board.name }}</span>
          </span>
          <TicketPriorityIcon :priority="ticket.priority" />
          <span v-if="overdue" class="rounded-md bg-red-500/12 px-1.5 leading-5 font-medium text-red-700 dark:bg-red-400/15 dark:text-red-300">Overdue</span>
          <span v-else-if="done" class="flex items-center gap-1"><StatusGlyph category="Done" class="size-3" /> Done</span>
        </span>
      </span>
      <AssigneeAvatars :assignees="ticket.assignees" />
    </template>

    <!-- What a line only shows with a colour, a mark or a picture. -->
    <span v-if="variant === 'line'" class="sr-only">
      , {{ ticket.key }}<template v-if="board"> on {{ board.name }}</template><template v-if="overdue">, overdue</template><template v-if="done">, done</template>
    </span>
  </RouterLink>
</template>
