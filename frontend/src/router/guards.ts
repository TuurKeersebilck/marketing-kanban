import type { RouteRecordNormalized, Router } from "vue-router";
import { useAuthStore } from "@/stores/auth";
import { setUnauthorizedHandler } from "@/services/api";
import { browser } from "@/lib/browser";

/**
 * Only same-app paths: "/boards/x" yes, "//evil.example" or "https://evil.example" no, so the
 * login page can't be used as an open redirect.
 */
export function safeRedirect(value: unknown): string {
  return typeof value === "string" && value.startsWith("/") && !value.startsWith("//") && !value.startsWith("/\\")
    ? value
    : "/";
}

/** The login URL, remembering where the user was unless that is the home page. */
export function loginUrl(returnTo?: string): string {
  return returnTo && returnTo !== "/" ? `/login?redirect=${encodeURIComponent(returnTo)}` : "/login";
}

/**
 * Starts loading the code of lazily loaded pages without waiting for it (#166). The router loads it again
 * itself after the guards; the browser hands both the same module. Components that are already there are
 * objects; a loader is a plain function (the same test the router uses).
 */
export function loadComponents(records: Pick<RouteRecordNormalized, "components">[]) {
  for (const record of records)
    for (const component of Object.values(record.components ?? {}))
      if (typeof component === "function" && !("displayName" in component) && !("props" in component) && !("__vccOpts" in component))
        void (component as () => Promise<unknown>)().catch(() => {}); // a failed load shows when the router tries
}

/** Sends signed-out users to /login (remembering where they were going), and signed-in users away from it. */
export function installAuthGuard(router: Router) {
  router.beforeEach(async (to, from) => {
    const auth = useAuthStore();
    // The page's code needs no session: it loads while we ask who is signed in, not after (#166).
    loadComponents(to.matched);
    if (!auth.checked) await auth.fetchMe();

    if (to.meta.public) return to.name === "login" && auth.isSignedIn ? safeRedirect(to.query.redirect) : true;
    if (auth.isSignedIn) {
      // Its data too, alongside its code. The page joins these requests; it shows its own errors. Not for
      // a change of only the query or hash: the page is already there and loaded.
      if (to.name !== from.name) void to.meta.prefetch?.().catch(() => {});
      return true;
    }
    return { name: "login", query: to.fullPath === "/" ? {} : { redirect: to.fullPath } };
  });

  // An expired or ended session on any API call: forget the user and reload into the login page. Unless another tab
  // just changed the password: this browser has a new session then, and the request was sent with the old one (#279).
  setUnauthorizedHandler(async () => {
    const auth = useAuthStore();
    const still = await auth.stillSignedIn();
    // Not known: nobody is sent away from what they were typing. The page shows the error, and the next request asks again.
    if (still !== false) return still === true;
    auth.clear();
    const current = router.currentRoute.value;
    // Not back to a page from an emailed link: that link is used up, and its token stays out of the address.
    if (current.name !== "login") browser.assign(loginUrl(current.meta.public ? undefined : current.fullPath));
    return false;
  });
}
