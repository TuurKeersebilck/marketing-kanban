import type { Router } from "vue-router";
import { useAuthStore } from "@/stores/auth";
import { setUnauthorizedHandler } from "@/services/api";

/**
 * Only same-app paths: "/boards/x" yes, "//evil.example" or "https://evil.example" no, so the
 * login page can't be used as an open redirect.
 */
export function safeRedirect(value: unknown): string {
  return typeof value === "string" && value.startsWith("/") && !value.startsWith("//") && !value.startsWith("/\\")
    ? value
    : "/";
}

/** Sends signed-out users to /login (remembering where they were going), and signed-in users away from it. */
export function installAuthGuard(router: Router) {
  router.beforeEach(async (to) => {
    const auth = useAuthStore();
    if (!auth.checked) await auth.fetchMe();

    if (to.meta.public) return to.name === "login" && auth.isSignedIn ? safeRedirect(to.query.redirect) : true;
    if (auth.isSignedIn) return true;
    return { name: "login", query: to.fullPath === "/" ? {} : { redirect: to.fullPath } };
  });

  // An expired or ended session on any API call: forget the user and go to the login page.
  setUnauthorizedHandler(() => {
    useAuthStore().clear();
    const current = router.currentRoute.value;
    if (current.name !== "login")
      void router.push({ name: "login", query: current.fullPath === "/" ? {} : { redirect: current.fullPath } });
  });
}
