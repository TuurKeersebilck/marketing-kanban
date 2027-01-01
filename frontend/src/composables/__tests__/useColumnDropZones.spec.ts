import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, ref } from "vue";
import { mount, type VueWrapper } from "@vue/test-utils";
import { droppedAtEnd, useColumnDropZones } from "@/composables/useColumnDropZones";

const box = (left: number, top: number, right: number, bottom: number) =>
  ({ left, top, right, bottom, width: right - left, height: bottom - top, x: left, y: top }) as DOMRect;

/**
 * A column like the board's sections: header, a scroll box around a list of two cards, Add ticket.
 * The list is 100..300 wide; its cards run from y 50 to 250, the scroll box shows 80..200 of them.
 */
function column() {
  document.body.innerHTML = `
    <section data-drop-zone>
      <h3 id="header">To Do</h3>
      <div id="scroll"><ol data-drop-list><li id="card1">One</li><li id="card2">Two</li></ol></div>
      <button id="add">Add ticket</button>
    </section>
    <section data-drop-zone id="readonly"><h3 id="readonly-header">Done</h3><ol></ol></section>
    <div id="outside"></div>`;
  const list = document.querySelector<HTMLElement>("[data-drop-list]")!;
  list.getBoundingClientRect = () => box(100, 50, 300, 250);
  document.getElementById("scroll")!.getBoundingClientRect = () => box(100, 80, 300, 200);
  document.getElementById("card1")!.getBoundingClientRect = () => box(100, 50, 300, 150);
  document.getElementById("card2")!.getBoundingClientRect = () => box(100, 150, 300, 250);
  return list;
}

/** The pointer moving during a drag (SortableJS's pointer mode: no native dragover). */
function moveOver(el: EventTarget, clientX: number, clientY: number) {
  el.dispatchEvent(new MouseEvent("mousemove", { bubbles: true, clientX, clientY }));
}

describe("useColumnDropZones (#117)", () => {
  const dragging = ref(true);
  let wrapper: VueWrapper;
  let seen: MouseEvent[];
  let list: HTMLElement;

  beforeEach(() => {
    dragging.value = true;
    list = column();
    seen = [];
    list.addEventListener("dragover", (e) => seen.push(e));
    document.elementFromPoint = vi.fn(() => null);
    wrapper = mount(defineComponent({ setup: () => (useColumnDropZones(dragging), () => h("div")) }));
  });
  afterEach(() => wrapper.unmount());

  it("over the header: hands the list a dragover just above its first card, moved inside it sideways", () => {
    moveOver(document.getElementById("header")!, 20, 70);
    expect(seen).toHaveLength(1);
    expect(seen[0]!.target).toBe(list);
    expect([seen[0]!.clientX, seen[0]!.clientY]).toEqual([101, 49]);
  });

  it("hands that dragover to the list's SortableJS instance, which doesn't listen for it in pointer mode", () => {
    const sortable = { handleEvent: vi.fn() };
    Object.assign(list, { Sortable1765000000000: sortable });
    moveOver(document.getElementById("header")!, 20, 70);
    moveOver(document.getElementById("header")!, 20, 70);
    expect(sortable.handleEvent).toHaveBeenCalledTimes(2); // added once, not once per move
    expect(sortable.handleEvent.mock.calls[0]![0].type).toBe("dragover");
  });

  it("hands it to a new SortableJS instance on the same list, not to the one it replaced", () => {
    const old = { handleEvent: vi.fn() };
    Object.assign(list, { Sortable1765000000000: old });
    moveOver(document.getElementById("header")!, 20, 70);
    const fresh = { handleEvent: vi.fn() };
    Object.assign(list, { Sortable1765000000000: fresh });
    moveOver(document.getElementById("header")!, 20, 70);
    expect(old.handleEvent).toHaveBeenCalledTimes(1);
    expect(fresh.handleEvent).toHaveBeenCalledTimes(1);
  });

  it("over Add ticket: just below the last card, even when the list has scrolled past that point", () => {
    // y 190 is inside the list's full box (50..250) but below the part the scroll box shows.
    moveOver(document.getElementById("add")!, 500, 190);
    expect(seen[0]!.target).toBe(list);
    expect([seen[0]!.clientX, seen[0]!.clientY]).toEqual([299, 251]);
  });

  it("beside a visible card: targets that card at the same height, so the card lands next to it", () => {
    const card = document.getElementById("card1")!;
    vi.mocked(document.elementFromPoint).mockReturnValue(card);
    moveOver(document.querySelector("section")!, 95, 120);
    expect(seen[0]!.target).toBe(card);
    expect([seen[0]!.clientX, seen[0]!.clientY]).toEqual([101, 120]);
  });

  it("remembers a drop below the cards of a column that doesn't draw them all, until the pointer is elsewhere (#269)", () => {
    const add = document.getElementById("add")!;
    moveOver(add, 150, 290);
    expect(droppedAtEnd(list)).toBe(false); // all drawn: the last card is the last
    list.dataset.undrawn = "";
    moveOver(add, 150, 290);
    expect(droppedAtEnd(list)).toBe(true);
    expect(droppedAtEnd(list)).toBe(false); // the next drag starts without it
    moveOver(add, 150, 290);
    moveOver(document.getElementById("outside")!, 900, 900);
    expect(droppedAtEnd(list)).toBe(true); // let go outside every column: it stays where it was last

    moveOver(add, 150, 290);
    moveOver(document.getElementById("card1")!, 150, 100);
    expect(droppedAtEnd(list)).toBe(false);
    moveOver(add, 150, 290);
    moveOver(document.getElementById("header")!, 150, 70);
    expect(droppedAtEnd(list)).toBe(false);
    moveOver(add, 150, 290);
    vi.mocked(document.elementFromPoint).mockReturnValue(document.getElementById("card1")!);
    moveOver(document.querySelector("section")!, 95, 120);
    expect(droppedAtEnd(list)).toBe(false);
  });

  it("leaves a move over the list itself to SortableJS", () => {
    moveOver(document.getElementById("card2")!, 150, 170);
    expect(seen).toHaveLength(0);
  });

  it("does nothing outside a column, over a column whose list takes no moves, or when no card is dragged", () => {
    moveOver(document.getElementById("outside")!, 0, 0);
    moveOver(document.getElementById("readonly-header")!, 0, 0);
    moveOver(document, 0, 0); // not an element: no error
    dragging.value = false;
    moveOver(document.getElementById("header")!, 20, 70);
    expect(seen).toHaveLength(0);
  });
});
