import { onUnmounted, ref, watchEffect, type Ref } from "vue";
import { APP_NAME } from "@/router/title";

/** Set by a view whose title comes from data (a board name); the layout shows it over route.meta.title. */
export const pageTitleOverride = ref<string | null>(null);

export function usePageTitle(title: Ref<string | null | undefined>) {
  watchEffect(() => {
    if (!title.value) return;
    pageTitleOverride.value = title.value;
    document.title = `${title.value} · ${APP_NAME}`;
  });
  onUnmounted(() => {
    pageTitleOverride.value = null;
  });
}
