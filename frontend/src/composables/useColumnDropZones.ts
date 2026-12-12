import type { Ref } from "vue";
import { useEventListener } from "@vueuse/core";

/**
 * While a card is dragged, the whole column under the pointer is the drop target, not only its list of
 * cards. SortableJS only reacts to the pointer over the list itself, so over a column's header, its
 * "Add ticket" button, its padding or the empty space below the cards the card stayed where it was.
 *
 * Over an element marked `data-drop-zone` but outside its list, this hands SortableJS a `dragover` on
 * that list at the same height (moved inside the list sideways): above the first card the card goes
 * first, below the last card it goes last, next to a card it lands by that card. SortableJS reads
 * `dragover` the same way in both of its modes: native drag-and-drop on desktop, and the touch
 * fallback on phones (`touchmove`, where the event target is where the touch started, so the element
 * under the finger is looked up instead).
 */
export function useColumnDropZones(dragging: Ref<boolean>) {
  function forward(x: number, y: number, under: Element | null): boolean {
    const zone = under?.closest<HTMLElement>("[data-drop-zone]");
    const list = zone?.querySelector<HTMLElement>("[data-testid=column-tickets]");
    if (!list || list.contains(under)) return false; // over the list itself: SortableJS handles it
    const rect = list.getBoundingClientRect();
    const fx = Math.min(Math.max(x, rect.left + 1), rect.right - 1);
    const hit = document.elementFromPoint(fx, y);
    const target = hit && list.contains(hit) ? hit : list;
    target.dispatchEvent(new MouseEvent("dragover", { bubbles: true, cancelable: true, clientX: fx, clientY: y }));
    return true;
  }

  useEventListener(document, "dragover", (e: DragEvent) => {
    if (!dragging.value) return;
    // Allow the drop here, so the cursor shows a move instead of "not allowed".
    if (forward(e.clientX, e.clientY, e.target as Element)) e.preventDefault();
  });

  useEventListener(
    document,
    "touchmove",
    (e: TouchEvent) => {
      const touch = e.touches[0];
      if (!dragging.value || !touch) return;
      forward(touch.clientX, touch.clientY, document.elementFromPoint(touch.clientX, touch.clientY));
    },
    { passive: true },
  );
}
