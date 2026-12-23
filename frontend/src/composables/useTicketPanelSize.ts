import { computed } from "vue";
import { useLocalStorage } from "@vueuse/core";

/**
 * How wide the ticket panel opens on larger screens (#191): two thirds of the window, or all of it.
 * One choice for every ticket, kept in this browser. Phones always get the full screen.
 */
export function useTicketPanelSize() {
  const stored = useLocalStorage<string>("mk.ticketPanelSize", "wide");
  /** Anything but "full" (an old or edited value) counts as the default. */
  const fullScreen = computed({
    get: () => stored.value === "full",
    set: (full) => (stored.value = full ? "full" : "wide"),
  });
  return { fullScreen };
}
