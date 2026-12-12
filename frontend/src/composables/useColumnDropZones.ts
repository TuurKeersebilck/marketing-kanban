import type { Ref } from "vue";
import { useEventListener } from "@vueuse/core";

/**
 * While a card is dragged, the whole column under the pointer is the drop target, not only its list of
 * cards. SortableJS only reacts to the pointer over the list itself, so over a column's header, its
 * "Add ticket" button, its padding or the empty space below the cards the card stayed where it was.
 *
 * Over an element marked `data-drop-zone` but outside its list (marked `data-drop-list`, only while
 * it accepts moves), this hands SortableJS a `dragover` on that list. Beside a visible card it is
 * moved inside the list sideways, so the card lands next to that card. Elsewhere it goes first when
 * the pointer is above the visible part of the list (the header) and last otherwise (Add ticket, the
 * space below), placed just outside the first or last card so SortableJS takes it as such, also when
 * a long column has scrolled those cards out of view.
 *
 * SortableJS reads `dragover` the same way in both of its modes: native drag-and-drop on desktop, and
 * the touch fallback (`touchmove`, where the event target is where the touch started, so the element
 * under the finger is looked up instead). Its own touch handling only looks at lists under the finger,
 * and this one only at points outside them, so a point is never handled twice.
 */
export function useColumnDropZones(dragging: Ref<boolean>) {
  function forward(x: number, y: number, under: EventTarget | null): boolean {
    if (!(under instanceof Element)) return false;
    const zone = under.closest<HTMLElement>("[data-drop-zone]");
    const list = zone?.querySelector<HTMLElement>("[data-drop-list]");
    if (!list || list.contains(under)) return false; // over the list itself: SortableJS handles it

    const rect = list.getBoundingClientRect();
    const fx = Math.min(Math.max(x, rect.left + 1), rect.right - 1);
    let fy = y;
    let target: Element = list;
    const hit = document.elementFromPoint(fx, y);
    if (hit && list.contains(hit) && hit !== list) {
      target = hit;
    } else {
      const cards = list.children;
      const first = cards[0]?.getBoundingClientRect();
      const last = cards[cards.length - 1]?.getBoundingClientRect();
      const visibleTop = Math.max(rect.top, list.parentElement?.getBoundingClientRect().top ?? rect.top);
      if (first && last) fy = y < visibleTop ? first.top - 1 : last.bottom + 1;
    }
    target.dispatchEvent(new MouseEvent("dragover", { bubbles: true, cancelable: true, clientX: fx, clientY: fy }));
    return true;
  }

  useEventListener(document, "dragover", (e: DragEvent) => {
    if (!dragging.value) return;
    // Allow the drop here, so the cursor shows a move instead of "not allowed".
    if (forward(e.clientX, e.clientY, e.target)) e.preventDefault();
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
