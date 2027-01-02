import { api } from "./api";

/** Someone's due dates for their own calendar (#260). */
export const calendarFeedService = {
  /** Since when it is on; null while it is off. The address isn't kept, so it can't be asked for again. */
  since: () => api.get<{ since: string | null }>("/me/calendar-feed").then((r) => r.data.since),
  /** Turns it on, or replaces the address: the one before stops at once. */
  newAddress: () => api.post<{ address: string; since: string }>("/me/calendar-feed").then((r) => r.data),
  turnOff: () => api.delete("/me/calendar-feed").then(() => true),
};
