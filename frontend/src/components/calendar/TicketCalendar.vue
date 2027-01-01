<script setup lang="ts">
import { computed, ref } from "vue";
import type { RouteLocationRaw } from "vue-router";
import { useElementSize } from "@vueuse/core";
import { CalendarDays, ChevronLeft, ChevronRight, Loader2 } from "@lucide/vue";
import CalendarTicket from "./CalendarTicket.vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { useDayDrag } from "@/composables/useDayDrag";
import { byDay, dayLabel, dayNumber, periodLabel, weekdayLabel, type CalendarMode, type CalendarPeriod } from "@/lib/calendarDays";
import type { Ticket } from "@/services/tickets";

/**
 * Tickets on their due date (business-rules#Calendar, #256), for one board and for all of them: a month or a week of days,
 * or a list of the days that have tickets where that doesn't fit, like on a phone. It only shows and reports: the page
 * gives the tickets, already filtered, and saves a drag.
 */
const props = defineProps<{
  tickets: Ticket[];
  period: CalendarPeriod;
  /** yyyy-MM-dd in the workspace timezone. */
  today: string;
  /** The link of a ticket. */
  to: (ticket: Ticket) => RouteLocationRaw;
  isDone: (ticket: Ticket) => boolean;
  /** Whether it can be dragged to another day. */
  canMove: (ticket: Ticket) => boolean;
  /** Given on the calendar of all boards: each ticket then shows its board. */
  boardOf?: (ticket: Ticket) => { name: string; prefix: string } | undefined;
  /** Tickets of this period are on their way. */
  loading?: boolean;
  /** Nothing is known about this period yet: empty days would be a guess. */
  pending?: boolean;
  /** This period couldn't be loaded. In place of the days: the buttons stay, to try another one. */
  error?: string | null;
  /** The page already says that its filters hide everything here. */
  filtered?: boolean;
  /** Why there is nothing here at all, when that isn't just this period. */
  emptyHint?: string;
}>();
const emit = defineEmits<{
  go: [by: 1 | -1];
  today: [];
  mode: [mode: CalendarMode];
  move: [ticket: Ticket, from: string, to: string];
  retry: [];
}>();

/** In a month a day shows at most this many lines; with more tickets the last one is "+3 more". */
const LINES = 4;

const root = ref<HTMLElement | null>(null);
const box = ref<HTMLElement | null>(null);
const { width } = useElementSize(root);
/** Seven days next to each other need about 90 pixels each. By the room there is, not by the window: the sidebar takes some. */
const asList = computed(() => width.value > 0 && width.value < 640);

const days = computed(() => byDay(props.tickets, props.isDone));
const on = (day: string) => days.value.get(day) ?? [];
const shownOn = (day: string) => (props.period.mode === "week" || on(day).length <= LINES ? on(day) : on(day).slice(0, LINES - 1));
const isOverdue = (ticket: Ticket) => !!ticket.dueDate && ticket.dueDate < props.today && !props.isDone(ticket);

/** In the list: the days of the month or week itself that have tickets. */
const listed = computed(() => props.period.weeks.flat().filter((day) => props.period.includes(day) && on(day).length));

const label = computed(() => periodLabel(props.period));
const unit = computed(() => (props.period.mode === "month" ? "month" : "week"));

const { dragged, over, onPointerDown } = useDayDrag<Ticket>(box, (ticket, from, to) => emit("move", ticket, from, to));
function onPress(event: PointerEvent, ticket: Ticket, day: string) {
  if (props.canMove(ticket)) onPointerDown(event, ticket, day);
}

/** The day opened with "+3 more". Kept while the dialog closes, so its text doesn't go first. */
const fullDay = ref("");
const fullDayOpen = ref(false);
function openDay(day: string) {
  fullDay.value = day;
  fullDayOpen.value = true;
}
</script>

<template>
  <div ref="root" class="flex min-h-0 flex-1 flex-col" data-testid="calendar">
    <div class="flex flex-wrap items-center gap-x-3 gap-y-2 px-4 pt-3 pb-3 sm:px-6">
      <div class="flex items-center gap-1">
        <Button variant="outline" size="sm" class="h-8" data-testid="calendar-today" @click="emit('today')">Today</Button>
        <Button variant="ghost" size="icon" class="size-8 text-muted-foreground hover:text-foreground" :aria-label="`Previous ${unit}`" data-testid="calendar-previous" @click="emit('go', -1)">
          <ChevronLeft class="size-4" />
        </Button>
        <Button variant="ghost" size="icon" class="size-8 text-muted-foreground hover:text-foreground" :aria-label="`Next ${unit}`" data-testid="calendar-next" @click="emit('go', 1)">
          <ChevronRight class="size-4" />
        </Button>
      </div>
      <h3 :class="['flex items-center gap-2 font-display text-lg leading-tight font-semibold', asList && 'order-first basis-full']" aria-live="polite" data-testid="calendar-title">
        {{ label }}
        <Loader2 v-if="loading" class="size-4 animate-spin text-muted-foreground" aria-hidden="true" data-testid="calendar-loading" />
      </h3>
      <div class="ml-auto flex rounded-lg bg-foreground/5 p-0.5 text-xs dark:bg-white/6" role="group" aria-label="Show a">
        <button
          v-for="m in (['month', 'week'] as const)"
          :key="m"
          type="button"
          :class="[
            'h-7 rounded-md px-2.5 font-medium transition-colors focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none',
            period.mode === m ? 'bg-card text-foreground shadow-card dark:bg-accent' : 'text-muted-foreground hover:text-foreground',
          ]"
          :aria-pressed="period.mode === m"
          :data-testid="`calendar-${m}`"
          @click="emit('mode', m)"
        >
          {{ m === "month" ? "Month" : "Week" }}
        </button>
      </div>
    </div>
    <p v-if="emptyHint && !asList && !error" class="px-4 pb-3 text-sm text-muted-foreground sm:px-6" data-testid="calendar-hint">{{ emptyHint }}</p>

    <ErrorState v-if="error" :message="error" @retry="emit('retry')" />

    <!-- Where seven days don't fit next to each other: the days that have tickets, under each other. -->
    <div v-else-if="asList" class="flex min-h-0 flex-1 flex-col gap-5 overflow-y-auto px-4 pb-6" data-testid="calendar-list">
      <!-- Also in another month while the tickets still are those of the one before: "nothing due" would be a guess. -->
      <LoadingState v-if="pending || (loading && !listed.length)" :rows="4" />
      <EmptyState
        v-else-if="!listed.length && !filtered"
        :icon="CalendarDays"
        :title="`Nothing due in ${period.mode === 'month' ? label : `the week of ${dayNumber(period.from, true)}`}`"
        :description="emptyHint ?? 'Tickets show here on their due date.'"
      />
      <section v-for="day in listed" v-else :key="day" :data-testid="`calendar-list-${day}`">
        <h4 :class="['mb-2 flex items-center gap-2 px-1 font-display text-sm font-semibold', day === today && 'text-ring']">
          {{ dayLabel(day, today) }}
          <span v-if="day === today" class="rounded-full bg-highlight px-2 font-sans text-[11px] leading-5 text-highlight-foreground">Today</span>
        </h4>
        <ul class="list-card">
          <li v-for="ticket in on(day)" :key="ticket.id">
            <CalendarTicket variant="row" :ticket="ticket" :to="to(ticket)" :done="isDone(ticket)" :overdue="isOverdue(ticket)" :board="boardOf?.(ticket)" />
          </li>
        </ul>
      </section>
    </div>

    <div v-else ref="box" class="min-h-0 flex-1 overflow-y-auto px-4 pb-4 sm:px-6" :aria-busy="pending || undefined">
      <div
        role="table"
        :aria-label="label"
        :class="['flex min-h-full flex-col', period.mode === 'month' ? 'overflow-clip rounded-xl bg-card shadow-card ring-1 ring-foreground/6 dark:ring-white/7' : 'gap-2']"
      >
        <div role="row" :class="['sticky top-0 z-10 grid shrink-0 grid-cols-7', period.mode === 'month' ? 'border-b bg-card' : 'gap-2 bg-background pb-1']">
          <div
            v-for="day in period.weeks[0]"
            :key="day"
            role="columnheader"
            :class="['flex items-center px-2 text-xs font-medium text-muted-foreground', period.mode === 'month' ? 'h-8' : 'h-9 gap-1.5']"
          >
            {{ weekdayLabel(day) }}
            <time
              v-if="period.mode === 'week'"
              :datetime="day"
              :class="['text-sm font-semibold tabular-nums', day === today ? 'rounded-full bg-highlight px-2 leading-6 text-highlight-foreground' : 'text-foreground']"
            >{{ dayNumber(day, day === period.from) }}<span v-if="day === today" class="sr-only"> today</span></time>
          </div>
        </div>
        <div
          v-for="week in period.weeks"
          :key="week[0]"
          role="row"
          :class="['grid flex-1 grid-cols-7', period.mode === 'month' ? 'min-h-28 divide-x divide-border/70 not-last:border-b' : 'gap-2']"
        >
          <!-- The whole day takes a dragged ticket, and lights up. -->
          <div
            v-for="day in week"
            :key="day"
            role="cell"
            :class="[
              '@container flex min-w-0 flex-col gap-1 p-1 transition-shadow',
              period.mode === 'week' && 'rounded-xl bg-lane @[8rem]:p-1.5',
              period.mode === 'month' && !period.includes(day) && 'bg-lane/60',
              over === day && 'bg-highlight/25 inset-ring-2 inset-ring-ring/70',
            ]"
            :data-day="day"
            :data-over="over === day || undefined"
            :data-testid="`day-${day}`"
          >
            <time
              v-if="period.mode === 'month'"
              :datetime="day"
              :class="[
                'flex h-6 w-fit min-w-6 items-center justify-center rounded-full px-1.5 text-xs font-medium tabular-nums',
                day === today ? 'bg-highlight font-semibold text-highlight-foreground' : period.includes(day) ? 'text-foreground' : 'text-muted-foreground',
              ]"
            >{{ dayNumber(day, day === period.from) }}<span v-if="day === today" class="sr-only"> today</span></time>
            <ul v-if="on(day).length" :class="['flex flex-col', period.mode === 'month' ? 'gap-0.5' : 'gap-1.5']">
              <li v-for="ticket in shownOn(day)" :key="ticket.id">
                <CalendarTicket
                  :class="[dragged?.item.id === ticket.id && 'opacity-40']"
                  :variant="period.mode === 'month' ? 'line' : 'card'"
                  :ticket="ticket"
                  :to="to(ticket)"
                  :done="isDone(ticket)"
                  :overdue="isOverdue(ticket)"
                  :board="boardOf?.(ticket)"
                  @pointerdown="(e: PointerEvent) => onPress(e, ticket, day)"
                />
              </li>
            </ul>
            <button
              v-if="shownOn(day).length < on(day).length"
              type="button"
              class="rounded-md px-1.5 py-0.5 text-left text-xs font-medium text-muted-foreground transition-colors hover:bg-foreground/[0.05] hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none dark:hover:bg-white/[0.07]"
              :aria-label="`${on(day).length - shownOn(day).length} more on ${dayLabel(day, today)}`"
              :data-testid="`more-${day}`"
              @click="openDay(day)"
            >
              +{{ on(day).length - shownOn(day).length }} more
            </button>
          </div>
        </div>
      </div>
    </div>

    <Dialog v-model:open="fullDayOpen">
      <DialogContent v-if="fullDay" class="flex flex-col gap-4 overflow-hidden" data-testid="calendar-day">
        <DialogHeader>
          <DialogTitle>{{ dayLabel(fullDay, today) }}</DialogTitle>
          <DialogDescription>{{ on(fullDay).length }} {{ on(fullDay).length === 1 ? "ticket" : "tickets" }} due</DialogDescription>
        </DialogHeader>
        <ul class="-mx-2 min-h-0 divide-y divide-border/70 overflow-y-auto">
          <li v-for="ticket in on(fullDay)" :key="ticket.id">
            <CalendarTicket variant="row" class="px-2!" :ticket="ticket" :to="to(ticket)" :done="isDone(ticket)" :overdue="isOverdue(ticket)" :board="boardOf?.(ticket)" @click="fullDayOpen = false" />
          </li>
        </ul>
      </DialogContent>
    </Dialog>
  </div>
</template>
