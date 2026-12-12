import { useRoute } from "vue-router";

/**
 * Reads the token from the link's #fragment (never sent to a server) and removes it from the
 * address bar, so it doesn't stay in the browser history or end up in a screenshot.
 */
export function useLinkToken(): string {
  const route = useRoute();
  const token = route.hash.replace(/^#/, "");
  if (token && typeof window !== "undefined") window.history.replaceState(window.history.state, "", route.path);
  return token;
}
