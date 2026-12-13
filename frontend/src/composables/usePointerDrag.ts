import { onBeforeUnmount, watchEffect, type Ref } from "vue";

/**
 * SortableJS options for every drag on the board (cards, backlog rows, column headers). In its own
 * pointer mode (`forceFallback`) instead of the browser's drag-and-drop, so the page keeps control of
 * the cursor: during a native drag the browser shows its own and CSS can't change it. The dragged copy
 * goes on <body>, so no scroll box or transform of the board can clip or shift it. A few pixels of
 * tolerance keep a click with a slight wobble a click (opening the ticket) instead of a drag.
 */
export const pointerDrag = { forceFallback: true, fallbackOnBody: true, fallbackTolerance: 3 } as const;

/** While `active`, the whole page shows the closed hand (`.is-dragging` in style.css). */
export function useGrabbingCursor(active: Ref<boolean>) {
  const root = document.documentElement;
  watchEffect(() => root.classList.toggle("is-dragging", active.value));
  onBeforeUnmount(() => root.classList.remove("is-dragging"));
}
