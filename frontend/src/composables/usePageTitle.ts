import { onUnmounted, ref, watchEffect, type Ref } from "vue";
import { useRoute } from "vue-router";
import { APP_NAME } from "@/router/title";

/** Set by a view whose title comes from data (a board name); the layout shows it over route.meta.title. */
export const pageTitleOverride = ref<string | null>(null);

/**
 * While the view is mounted, its data title replaces route.meta.title in the header and the tab.
 * Null (still loading, not found) falls back to the route's title. Also re-applied after every
 * navigation, because the router's afterEach writes route.meta.title into the tab.
 */
export function usePageTitle(title: Ref<string | null | undefined>) {
  const route = useRoute();
  watchEffect(() => {
    void route.fullPath;
    pageTitleOverride.value = title.value || null;
    if (title.value) document.title = `${title.value} · ${APP_NAME}`;
    else if (route.meta.title) document.title = `${route.meta.title} · ${APP_NAME}`;
  }, { flush: "post" });
  onUnmounted(() => {
    pageTitleOverride.value = null;
  });
}
