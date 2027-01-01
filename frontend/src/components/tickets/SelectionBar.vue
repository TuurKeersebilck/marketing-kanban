<script setup lang="ts">
import { computed, nextTick, ref, shallowRef, watch } from "vue";
import { useEventListener } from "@vueuse/core";
import { Archive, ArrowRight, CalendarDays, Flag, Loader2, Tag, UserRound, X } from "@lucide/vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import AssigneeMenu from "@/components/tickets/AssigneeMenu.vue";
import LabelMenu from "@/components/tickets/LabelMenu.vue";
import TicketPriorityIcon from "@/components/tickets/TicketPriorityIcon.vue";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { Label as FieldLabel } from "@/components/ui/label";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { FIELD_MAX_DAY, FIELD_MIN_DAY, isPlausibleDay } from "@/lib/ticketFields";
import type { Column } from "@/services/boards";
import type { Label } from "@/services/labels";
import { TICKET_PRIORITIES, type BulkChange, type Ticket, type UserRef } from "@/services/tickets";

/** What can be done with the ticked tickets (#257). A choice is sent at once, for all of them. */
const props = defineProps<{
  tickets: Ticket[];
  columns: Column[];
  assignable: UserRef[];
  labels: Label[];
  busy?: boolean;
}>();
const emit = defineEmits<{
  /** `name`: of the column, person or label, for the message. */
  change: [change: BulkChange, name: string];
  clear: [];
}>();

/** What is on all tickets, and what only on some: a tick and a dash in the menus. */
function spread<T extends { id: string }>(of: (ticket: Ticket) => T[]) {
  const counts = new Map<string, { item: T; n: number }>();
  for (const ticket of props.tickets)
    for (const item of of(ticket)) counts.set(item.id, { item, n: (counts.get(item.id)?.n ?? 0) + 1 });
  const found = [...counts.values()];
  return {
    all: found.filter((f) => f.n === props.tickets.length).map((f) => f.item),
    some: found.filter((f) => f.n < props.tickets.length).map((f) => f.item),
  };
}
const people = computed(() => spread((t) => t.assignees));
const labelled = computed(() => spread((t) => t.labels));
const allHave = (test: (ticket: Ticket) => boolean) => props.tickets.every(test);

function onPerson(userId: string, assign: boolean) {
  // On some of them, but disabled or off the board since: nobody can be given to all then, only taken off.
  if (props.assignable.length && !props.assignable.some((u) => u.id === userId)) assign = false;
  const name = [...props.assignable, ...people.value.all, ...people.value.some].find((u) => u.id === userId)?.displayName ?? "";
  emit("change", { action: assign ? "Assign" : "Unassign", userId }, name);
}
function onLabel(labelId: string, add: boolean) {
  emit("change", { action: add ? "AddLabel" : "RemoveLabel", labelId }, props.labels.find((l) => l.id === labelId)?.name ?? "");
}

const dueOpen = ref(false);
const day = ref("");
function onDueOpen(open: boolean) {
  dueOpen.value = open;
  // Filled in when it is the same on all of them.
  if (open) day.value = (allHave((t) => t.dueDate === props.tickets[0]?.dueDate) && props.tickets[0]?.dueDate) || "";
}
function setDueDate(dueDate: string | null) {
  if (dueDate !== null && !isPlausibleDay(dueDate)) return;
  dueOpen.value = false;
  emit("change", { action: "SetDueDate", dueDate }, "");
}

/** A button is switched off while its action runs, and the focus it had is then nowhere: the keyboard would start at the top of the page. */
const used = shallowRef<HTMLElement | null>(null);
watch(() => props.busy, async (busy) => {
  if (busy) return;
  await nextTick();
  if (!document.activeElement || document.activeElement === document.body) used.value?.focus();
});

/** Escape ends it, unless it is for something open on top (a menu, the ticket) or for a field. Before those see it: they are gone after. */
useEventListener(window, "keydown", (event: KeyboardEvent) => {
  if (event.key !== "Escape" || event.defaultPrevented || event.isComposing) return;
  if ((event.target as Element | null)?.closest?.("input, textarea, select, [contenteditable=true]")) return;
  const layers = [...document.querySelectorAll("[data-dismissable-layer]")];
  if (layers.some((layer) => !layer.querySelector("[role=tooltip]"))) return;
  emit("clear");
}, { capture: true });

/** Where they don't fit in one row with the count: the icon above the word, in a row of their own. */
const buttonClass = "@max-2xl:h-12 @max-2xl:min-w-0 @max-2xl:flex-1 @max-2xl:flex-col @max-2xl:gap-1 @max-2xl:px-0 @max-2xl:text-[11px] @max-2xl:leading-none";
</script>

<template>
  <div class="@container mx-4 mt-2 mb-4 max-w-5xl shrink-0 sm:mx-6" role="region" aria-label="Change the selected tickets" data-testid="selection-bar" @focusin="(event: FocusEvent) => (used = event.target as HTMLElement)">
    <div class="flex flex-wrap items-center gap-1 rounded-xl bg-card p-1.5 shadow-lift ring-1 ring-foreground/8 dark:ring-white/10">
      <p class="flex items-center gap-2 pr-2 pl-2.5 text-sm font-semibold tabular-nums @max-2xl:flex-1" role="status" data-testid="selection-count">
        {{ tickets.length }} selected
        <Loader2 v-if="busy" class="size-4 animate-spin text-muted-foreground" aria-label="Busy" />
      </p>
      <div class="flex items-center gap-0.5 @max-2xl:order-last @max-2xl:w-full">
        <DropdownMenu>
          <DropdownMenuTrigger as-child :disabled="busy">
            <Button variant="ghost" size="sm" :class="buttonClass" data-testid="bulk-move"><ArrowRight class="size-4" />Move</Button>
          </DropdownMenuTrigger>
          <DropdownMenuContent align="start" class="w-52" data-testid="bulk-move-menu">
            <DropdownMenuLabel>Move to</DropdownMenuLabel>
            <DropdownMenuSeparator />
            <DropdownMenuItem
              v-for="column in columns"
              :key="column.id"
              :disabled="allHave((t) => t.columnId === column.id)"
              :data-testid="`bulk-move-${column.name}`"
              @select="emit('change', { action: 'Move', columnId: column.id }, column.name)"
            >
              <StatusGlyph :category="column.category" /> <span class="truncate">{{ column.name }}</span>
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
        <AssigneeMenu :assignees="people.all" :partly="people.some" :options="assignable" :disabled="busy" @toggle="onPerson">
          <Button variant="ghost" size="sm" :class="buttonClass" data-testid="bulk-assign"><UserRound class="size-4" />Assign</Button>
        </AssigneeMenu>
        <LabelMenu :selected="labelled.all" :partly="labelled.some" :options="labels" :disabled="busy" @toggle="onLabel">
          <Button variant="ghost" size="sm" :class="buttonClass" data-testid="bulk-label"><Tag class="size-4" />Label</Button>
        </LabelMenu>
        <DropdownMenu>
          <DropdownMenuTrigger as-child :disabled="busy">
            <Button variant="ghost" size="sm" :class="buttonClass" data-testid="bulk-priority"><Flag class="size-4" />Priority</Button>
          </DropdownMenuTrigger>
          <DropdownMenuContent align="start" class="w-44" data-testid="bulk-priority-menu">
            <DropdownMenuLabel>Priority</DropdownMenuLabel>
            <DropdownMenuSeparator />
            <DropdownMenuItem
              v-for="p in [...TICKET_PRIORITIES].reverse()"
              :key="p"
              :disabled="allHave((t) => t.priority === p)"
              :data-testid="`bulk-priority-${p}`"
              @select="emit('change', { action: 'SetPriority', priority: p }, '')"
            >
              <TicketPriorityIcon :priority="p" class="text-sm" />
            </DropdownMenuItem>
            <DropdownMenuItem :disabled="allHave((t) => !t.priority)" data-testid="bulk-priority-none" @select="emit('change', { action: 'SetPriority', priority: null }, '')">
              No priority
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
        <Popover :open="dueOpen" @update:open="onDueOpen">
          <PopoverTrigger as-child>
            <Button variant="ghost" size="sm" :class="buttonClass" :disabled="busy" data-testid="bulk-due"><CalendarDays class="size-4" />Due date</Button>
          </PopoverTrigger>
          <PopoverContent align="start" class="w-64 p-3" data-testid="bulk-due-menu">
            <form class="flex flex-col gap-3" @submit.prevent="setDueDate(day)">
              <div class="flex flex-col gap-1.5">
                <FieldLabel for="bulk-due-day">Due date</FieldLabel>
                <Input id="bulk-due-day" v-model="day" type="date" :min="FIELD_MIN_DAY" :max="FIELD_MAX_DAY" data-testid="bulk-due-day" />
              </div>
              <div class="flex items-center gap-2">
                <Button type="submit" size="sm" :disabled="!isPlausibleDay(day)" data-testid="bulk-due-set">Set</Button>
                <Button type="button" size="sm" variant="ghost" :disabled="allHave((t) => !t.dueDate)" data-testid="bulk-due-none" @click="setDueDate(null)">
                  Remove due date
                </Button>
              </div>
            </form>
          </PopoverContent>
        </Popover>
        <Button variant="ghost" size="sm" :class="buttonClass" :disabled="busy" data-testid="bulk-archive" @click="emit('change', { action: 'Archive' }, '')">
          <Archive class="size-4" />Archive
        </Button>
      </div>
      <Button variant="ghost" size="sm" class="ml-auto text-muted-foreground hover:text-foreground" data-testid="selection-clear" @click="emit('clear')">
        <X class="size-4" /><span class="@2xl:@max-4xl:sr-only">Clear</span>
      </Button>
    </div>
  </div>
</template>
