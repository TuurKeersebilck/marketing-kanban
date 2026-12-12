import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, ref } from "vue";
import { mount, type VueWrapper } from "@vue/test-utils";
import { useColumnDropZones } from "@/composables/useColumnDropZones";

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

function dragOver(el: EventTarget, clientX: number, clientY: number) {
  const event = new MouseEvent("dragover", { bubbles: true, cancelable: true, clientX, clientY });
  el.dispatchEvent(event);
  return event;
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
    const event = dragOver(document.getElementById("header")!, 20, 70);
    expect(seen).toHaveLength(1); // only ours: the original event never reaches the list
    expect(seen[0]!.target).toBe(list);
    expect([seen[0]!.clientX, seen[0]!.clientY]).toEqual([101, 49]);
    expect(event.defaultPrevented).toBe(true);
  });

  it("over Add ticket: just below the last card, even when the list has scrolled past that point", () => {
    // y 190 is inside the list's full box (50..250) but below the part the scroll box shows.
    dragOver(document.getElementById("add")!, 500, 190);
    expect(seen[0]!.target).toBe(list);
    expect([seen[0]!.clientX, seen[0]!.clientY]).toEqual([299, 251]);
  });

  it("beside a visible card: targets that card at the same height, so the card lands next to it", () => {
    const card = document.getElementById("card1")!;
    vi.mocked(document.elementFromPoint).mockReturnValue(card);
    dragOver(document.querySelector("section")!, 95, 120);
    expect(seen[0]!.target).toBe(card);
    expect([seen[0]!.clientX, seen[0]!.clientY]).toEqual([101, 120]);
  });

  it("leaves a dragover over the list itself to SortableJS", () => {
    dragOver(document.getElementById("card2")!, 150, 170);
    expect(seen).toHaveLength(1);
    expect(seen[0]!.clientX).toBe(150);
  });

  it("does nothing outside a column, over a column whose list takes no moves, or when no card is dragged", () => {
    expect(dragOver(document.getElementById("outside")!, 0, 0).defaultPrevented).toBe(false);
    expect(dragOver(document.getElementById("readonly-header")!, 0, 0).defaultPrevented).toBe(false);
    expect(dragOver(document, 0, 0).defaultPrevented).toBe(false); // not an element: no error
    dragging.value = false;
    dragOver(document.getElementById("header")!, 20, 70);
    expect(seen).toHaveLength(0);
  });
});
