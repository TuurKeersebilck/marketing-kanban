import { computed, onBeforeUnmount, readonly, ref, shallowRef, type Ref } from "vue";
import { swallowNextClick, useActiveDrag } from "./usePointerDrag";

/** Like the board's cards: a click with a slight wobble stays a click. */
const TOLERANCE = 3;
/** Within this many pixels of the top or bottom of the scroll box it scrolls along. */
const EDGE = 48;

/**
 * Dragging a ticket to another day of the calendar (#256). Not SortableJS, like on the board: a day has no order to drop
 * into, so the whole day is the target and lights up, and nothing moves until the ticket is dropped. A copy of the ticket
 * follows the pointer; the day under it is the closest element with `data-day` inside `box`, which also scrolls along at its edges.
 *
 * Not with a finger: that scrolls, as everywhere (business-rules#Phones), and so does a pen in some browsers, which ends the
 * drag (`pointercancel`). Escape puts the ticket back.
 */
export function useDayDrag<T extends { id: string }>(box: Ref<HTMLElement | null>, drop: (item: T, from: string, to: string) => void) {
  const dragged = shallowRef<{ item: T; from: string } | null>(null);
  /** The day under the pointer, while that is another one than it came from. */
  const over = ref<string | null>(null);
  useActiveDrag(computed(() => dragged.value !== null));

  let pressed: { item: T; from: string; element: HTMLElement; x: number; y: number } | null = null;
  let at = { x: 0, y: 0 };
  let copy: HTMLElement | null = null;
  let frame = 0;
  let listening: AbortController | null = null;

  function onPointerDown(event: PointerEvent, item: T, from: string) {
    if (event.button !== 0 || event.pointerType === "touch" || event.ctrlKey || event.metaKey || event.shiftKey || pressed) return;
    pressed = { item, from, element: event.currentTarget as HTMLElement, x: event.clientX, y: event.clientY };
    listening = new AbortController();
    const options = { signal: listening.signal, capture: true };
    window.addEventListener("pointermove", onMove, options);
    window.addEventListener("pointerup", onUp, options);
    window.addEventListener("pointercancel", stop, options);
    // Not in the capture phase: then it also hears the ticket that was clicked before lose its focus.
    window.addEventListener("blur", stop, { signal: listening.signal });
    window.addEventListener("keydown", onKey, options);
  }

  function onMove(event: PointerEvent) {
    at = { x: event.clientX, y: event.clientY };
    if (!pressed) return;
    // Let go without a pointerup: in a menu that opened meanwhile, or with the right button still down.
    if (!(event.buttons & 1)) return stop();
    if (!dragged.value) {
      if (Math.hypot(at.x - pressed.x, at.y - pressed.y) <= TOLERANCE) return;
      pickUp(pressed);
    }
    follow();
  }

  function pickUp({ item, from, element, x, y }: NonNullable<typeof pressed>) {
    const rect = element.getBoundingClientRect();
    const ticket = element.cloneNode(true) as HTMLElement;
    ticket.classList.add("sortable-fallback"); // the look of everything that is dragged here (style.css)
    // A box as wide as the day, as the ticket had: what it shows depends on that (its container queries).
    copy = document.createElement("div");
    copy.append(ticket);
    copy.setAttribute("aria-hidden", "true");
    copy.style.containerType = "inline-size";
    Object.assign(copy.style, {
      position: "fixed", left: `${rect.left - x}px`, top: `${rect.top - y}px`, width: `${rect.width}px`, zIndex: "100", pointerEvents: "none",
    });
    document.body.append(copy);
    dragged.value = { item, from };
    frame = requestAnimationFrame(scrollAlong);
  }

  function follow() {
    if (copy) copy.style.translate = `${at.x}px ${at.y}px`;
    const day = document.elementFromPoint(at.x, at.y)?.closest<HTMLElement>("[data-day]");
    const here = day && box.value?.contains(day) ? day.dataset.day! : null;
    over.value = here === dragged.value?.from ? null : here;
  }

  function scrollAlong() {
    const rect = box.value?.getBoundingClientRect();
    if (box.value && rect && at.x >= rect.left && at.x <= rect.right) {
      if (at.y < rect.top + EDGE) box.value.scrollTop -= 8;
      else if (at.y > rect.bottom - EDGE) box.value.scrollTop += 8;
    }
    // Every time, also when the pointer rests: the wheel, or a row that grows by someone else's change, puts another day under it.
    follow();
    frame = requestAnimationFrame(scrollAlong);
  }

  function onUp() {
    const from = dragged.value;
    const to = over.value;
    stop();
    if (from && to) drop(from.item, from.from, to);
  }

  function onKey(event: KeyboardEvent) {
    if (event.key !== "Escape" || !dragged.value) return;
    event.preventDefault();
    event.stopPropagation();
    stop();
    // The button is still down: letting go above the ticket itself must not open it.
    window.addEventListener("pointerup", swallowNextClick, { capture: true, once: true });
  }

  function stop() {
    listening?.abort();
    cancelAnimationFrame(frame);
    copy?.remove();
    pressed = copy = listening = null;
    over.value = null;
    dragged.value = null;
  }
  onBeforeUnmount(stop);

  return { dragged: readonly(dragged), over: readonly(over), onPointerDown };
}
