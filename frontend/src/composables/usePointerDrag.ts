import { onBeforeUnmount, watch, type Ref } from "vue";

/**
 * SortableJS options for every drag on the board (cards, backlog rows, column headers). In its own
 * pointer mode (`forceFallback`) instead of the browser's drag-and-drop, so the page keeps control of
 * the cursor: during a native drag the browser shows its own and CSS can't change it. The dragged copy
 * goes on <body>, so no scroll box or transform of the board can clip or shift it. A few pixels of
 * tolerance keep a click with a slight wobble a click (opening the ticket) instead of a drag.
 */
export const pointerDrag = { forceFallback: true, fallbackOnBody: true, fallbackTolerance: 3 } as const;

/** Stops a click in the current task from reaching anything, then steps aside. */
export function swallowNextClick() {
  const swallow = (e: Event) => {
    e.preventDefault();
    e.stopPropagation();
  };
  window.addEventListener("click", swallow, { capture: true, once: true });
  setTimeout(() => window.removeEventListener("click", swallow, { capture: true }));
}

/**
 * While `active` (a card or column is being dragged), the whole page shows the closed hand
 * (`.is-dragging` in style.css). When it ends, the click a browser may fire for the mouseup is
 * swallowed: releasing a card on itself must not open it. SortableJS means to block that click, but
 * in pointer mode every dragover clears its flag; Chrome sends none, other browsers might.
 * Watched synchronously, so the guard is in place before the mouseup's click is dispatched.
 */
export function useActiveDrag(active: Ref<boolean>) {
  const root = document.documentElement;
  watch(
    active,
    (now, before) => {
      root.classList.toggle("is-dragging", now);
      if (before && !now) swallowNextClick();
    },
    { flush: "sync", immediate: true },
  );
  onBeforeUnmount(() => root.classList.remove("is-dragging"));
}
