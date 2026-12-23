import { defineAsyncComponent, type Component } from "vue";
import LoadFailed from "@/components/common/LoadFailed.vue";

/**
 * A heavy part of a page, loaded when it is first shown. When its file can't be loaded (gone, because the app was
 * updated while this tab was open, or no connection) it says so in its place instead of leaving a hole (#218).
 */
export const lazyComponent = <T extends Component>(loader: () => Promise<{ default: T }>) =>
  defineAsyncComponent<T>({ loader, errorComponent: LoadFailed });
