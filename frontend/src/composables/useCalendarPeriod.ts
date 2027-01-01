import { computed, shallowRef, type Ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { dayIn, parsePeriod, periodOf, periodToQuery, step, type CalendarMode, type ChosenPeriod } from "@/lib/calendarDays";

/**
 * Which month or week the calendar shows (#256). It lives in the address, like the filters, so it can be shared and is
 * still there after opening a ticket. Going to another period replaces the address: Back leaves the calendar, not month by month.
 */
export function useCalendarPeriod(today: Ref<string>) {
  const route = useRoute();
  const router = useRouter();
  /** Not in the address yet (`router.replace` is asynchronous): a second click on Next counts on from here. */
  const requested = shallowRef<ChosenPeriod | null>(null);
  const chosen = computed(() => requested.value ?? parsePeriod(route.query));
  const period = computed(() => periodOf(chosen.value.mode, chosen.value.day ?? today.value));

  function show(mode: CalendarMode, day: string) {
    const next = { mode, day: periodOf(mode, day).includes(today.value) ? null : day };
    requested.value = next;
    void router.replace({ query: periodToQuery(next, route.query) }).finally(() => {
      if (requested.value === next) requested.value = null;
    });
  }

  return {
    period,
    go: (by: 1 | -1) => show(period.value.mode, step(period.value.mode, chosen.value.day ?? today.value, by)),
    goToday: () => show(period.value.mode, today.value),
    setMode: (mode: CalendarMode) => show(mode, dayIn(mode, period.value, today.value)),
  };
}
