import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, ref } from "vue";
import { mount, type VueWrapper } from "@vue/test-utils";
import { useColumnDropZones } from "@/composables/useColumnDropZones";

/** A column: header, list with one card, and an Add ticket button, like the board's sections. */
function column() {
  document.body.innerHTML = `
    <section data-drop-zone>
      <h3 id="header">To Do</h3>
      <ol data-testid="column-tickets"><li id="card">Card</li></ol>
      <button id="add">Add ticket</button>
    </section>
    <div id="outside"></div>`;
  const list = document.querySelector("ol")!;
  list.getBoundingClientRect = () => ({ left: 100, right: 300, top: 50, bottom: 90, width: 200, height: 40, x: 100, y: 50 }) as DOMRect;
  return list;
}

function dragOver(el: Element, clientX: number, clientY: number) {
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

  it("hands a dragover over the header to the column's list, moved inside it sideways", () => {
    const event = dragOver(document.getElementById("header")!, 20, 30);
    expect(seen).toHaveLength(1); // only ours: the original event never reaches the list
    const forwarded = seen[0]!;
    expect([forwarded.clientX, forwarded.clientY]).toEqual([101, 30]);
    expect(forwarded.target).toBe(list);
    expect(event.defaultPrevented).toBe(true);
  });

  it("targets the card at that height when there is one, so it lands next to it", () => {
    const card = document.getElementById("card")!;
    vi.mocked(document.elementFromPoint).mockReturnValue(card);
    dragOver(document.getElementById("add")!, 500, 70);
    expect(seen[0]!.target).toBe(card);
    expect(seen[0]!.clientX).toBe(299);
  });

  it("leaves a dragover over the list itself to SortableJS", () => {
    dragOver(document.getElementById("card")!, 150, 70);
    expect(seen).toHaveLength(1);
    expect(seen[0]!.clientX).toBe(150);
  });

  it("does nothing outside a column or when no card is dragged", () => {
    expect(dragOver(document.getElementById("outside")!, 0, 0).defaultPrevented).toBe(false);
    dragging.value = false;
    dragOver(document.getElementById("header")!, 20, 30);
    expect(seen).toHaveLength(0);
  });
});
