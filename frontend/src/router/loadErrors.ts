import { START_LOCATION, type Router } from "vue-router";
import { useAppToast } from "@/composables/useAppToast";
import { browser } from "@/lib/browser";

/**
 * A page whose code can't be loaded (#218). Usually the app was updated while this tab was open: the file this version
 * asks for is gone, and without this a click did nothing at all. Vite tells which errors are about loading a file.
 */
export function installLoadErrorHandler(router: Router) {
  const loadErrors = new WeakSet<object>();
  window.addEventListener("vite:preloadError", (event) => loadErrors.add(event.payload));

  router.onError(async (error, to, from) => {
    if (typeof error !== "object" || error === null || !loadErrors.has(error)) {
      console.error(error); // what the router does itself without a handler
      return;
    }
    // This tab was only just loaded, so loading it again on our own could go on forever.
    if (from === START_LOCATION) return useAppToast().loadFailed(() => browser.reload());
    // Without a connection the browser would replace the app with its own error page: stay where we are.
    if (await serverAnswers()) browser.assign(to.fullPath);
    else useAppToast().loadFailed(() => browser.assign(to.fullPath));
  });
}

const serverAnswers = () =>
  fetch("/", { cache: "no-store" }).then(
    (r) => r.ok,
    () => false,
  );
