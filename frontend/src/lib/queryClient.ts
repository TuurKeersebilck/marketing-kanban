import { QueryClient } from "@tanstack/vue-query";

/**
 * The app's one TanStack Query client (#166): it keeps what Home and My tasks loaded last, so coming back
 * shows it at once while a fresh copy loads; shares a request that is still running; and refreshes when you
 * come back to the tab. A module, not only the plugin's, so the router can start a page's request early and
 * the auth store can empty it when the signed-in user changes.
 *
 * - `staleTime` 5 s: what the router loaded just before the page opened isn't asked for a second time; a
 *   page opened again later still refreshes, as the pages always did
 * - `retry` off: an error shows at once with Try again, as before; 4xx answers wouldn't get better anyway
 */
export const queryClient = new QueryClient({
  defaultOptions: {
    queries: { staleTime: 5_000, retry: false },
  },
});
