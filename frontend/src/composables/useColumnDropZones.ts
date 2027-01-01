import type { Ref } from "vue";
import { useEventListener } from "@vueuse/core";

/** The SortableJS instance each list was given as its `dragover` listener (see `listenFor`). */
const listening = new WeakMap<HTMLElement, EventListenerObject>();

/**
 * SortableJS keeps its instance on the list element under a key starting with "Sortable" (its
 * `Sortable.get`, which vue-draggable-plus doesn't export). The instance handles DOM events itself
 * (`handleEvent`). Added once per instance; a new instance on the same element replaces the old
 * one, so a destroyed instance never handles a forwarded dragover.
 */
function listenFor(list: HTMLElement) {
  const key = Object.keys(list).find((k) => k.startsWith("Sortable"));
  const sortable = key ? (list as unknown as Record<string, EventListenerObject | undefined>)[key] : undefined;
  const previous = listening.get(list);
  if (previous === sortable) return;
  if (previous) list.removeEventListener("dragover", previous);
  if (sortable?.handleEvent) {
    list.addEventListener("dragover", sortable);
    listening.set(list, sortable);
  } else listening.delete(list);
}

/** Dropped on the part of a column below its cards while not all of them are drawn: it goes below those too. */
export function droppedAtEnd(list: HTMLElement) {
  const atEnd = list.hasAttribute("data-drop-at-end");
  list.removeAttribute("data-drop-at-end");
  return atEnd;
}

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
 * A long column draws only its first cards (`data-undrawn`, #269). "Last" is then not where SortableJS can put the card,
 * so the list is marked `data-drop-at-end` for whoever handles the drop (`droppedAtEnd`), until the pointer puts the card
 * somewhere else. Outside every column it puts it nowhere: the card stays at the end, as it does in a column drawn whole.
 *
 * The board drags in SortableJS's pointer mode (`pointerDrag`), so this follows `mousemove` and
 * `touchmove` (where the event target is where the touch started, so the element under the finger is
 * looked up instead). In that mode a list doesn't listen for `dragover` itself, so its SortableJS
 * instance is added as the listener first. SortableJS only looks at lists under the pointer, and this
 * only at points outside them, so a point is never handled twice.
 */
export function useColumnDropZones(dragging: Ref<boolean>) {
  function forward(x: number, y: number, under: EventTarget | null): boolean {
    if (!(under instanceof Element)) return false;
    const zone = under.closest<HTMLElement>("[data-drop-zone]");
    const list = zone?.querySelector<HTMLElement>("[data-drop-list]");
    if (!list) return false;
    list.toggleAttribute("data-drop-at-end", false);
    if (list.contains(under)) return false; // over the list itself: SortableJS handles it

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
      list.toggleAttribute("data-drop-at-end", y >= visibleTop && list.hasAttribute("data-undrawn"));
    }
    listenFor(list);
    target.dispatchEvent(new MouseEvent("dragover", { bubbles: true, cancelable: true, clientX: fx, clientY: fy }));
    return true;
  }

  useEventListener(document, "mousemove", (e: MouseEvent) => {
    if (dragging.value) forward(e.clientX, e.clientY, e.target);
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
