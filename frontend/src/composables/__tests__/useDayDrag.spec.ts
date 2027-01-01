import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, ref } from "vue";
import { mount, type VueWrapper } from "@vue/test-utils";
import { useDayDrag } from "@/composables/useDayDrag";

describe("useDayDrag (#256)", () => {
  const drop = vi.fn();
  const clicked = vi.fn();
  let drag: ReturnType<typeof useDayDrag<{ id: string }>>;
  let wrapper: VueWrapper;
  let under: Element | null = null;

  beforeEach(() => {
    vi.clearAllMocks();
    const Days = defineComponent({
      setup() {
        const box = ref<HTMLElement | null>(null);
        drag = useDayDrag(box, drop);
        return () => [
          h("div", { ref: box }, [
            h("div", { "data-day": "2027-01-05" }, [h("a", { id: "ticket", tabindex: 0, onClick: clicked, onPointerdown: (e: PointerEvent) => drag.onPointerDown(e, { id: "t1" }, "2027-01-05") }, "Newsletter")]),
            h("div", { "data-day": "2027-01-06" }, [h("i", { id: "inside" })]),
          ]),
          h("div", { "data-day": "2027-01-07", id: "elsewhere" }),
        ];
      },
    });
    wrapper = mount(Days, { attachTo: document.body });
    document.elementFromPoint = () => under;
  });
  afterEach(async () => {
    wrapper.unmount();
    await new Promise((r) => setTimeout(r)); // a drop swallows the click of its own task
  });

  const ticket = () => document.querySelector<HTMLElement>("#ticket")!;
  const press = (over: PointerEventInit = {}) =>
    ticket().dispatchEvent(new PointerEvent("pointerdown", { bubbles: true, button: 0, pointerType: "mouse", clientX: 10, clientY: 10, ...over }));
  const moveTo = (x: number, target: string | null) => {
    under = target ? document.querySelector(target) : null;
    window.dispatchEvent(new PointerEvent("pointermove", { clientX: x, clientY: 10, buttons: 1 }));
  };
  const release = () => window.dispatchEvent(new PointerEvent("pointerup"));
  const copies = () => document.querySelectorAll(".sortable-fallback").length;

  it("drops on the day under the pointer, and leaves nothing behind", () => {
    press();
    moveTo(60, "#inside");
    expect([drag.dragged.value?.item.id, drag.over.value, copies()]).toEqual(["t1", "2027-01-06", 1]);
    release();
    expect(drop.mock.calls).toEqual([[{ id: "t1" }, "2027-01-05", "2027-01-06"]]);
    expect([drag.dragged.value, drag.over.value, copies()]).toEqual([null, null, 0]);
    moveTo(90, "#inside");
    expect(copies()).toBe(0);
  });

  it("follows the day under a pointer that doesn't move, as with the wheel", async () => {
    press();
    moveTo(60, "#inside");
    under = document.querySelector("#elsewhere"); // scrolled along under the mouse
    await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
    expect(drag.over.value).toBeNull();
    release();
    expect(drop).not.toHaveBeenCalled();
  });

  it("a click with a slight wobble stays a click", () => {
    press();
    moveTo(12, "#ticket");
    expect(copies()).toBe(0);
    release();
    ticket().click();
    expect(clicked).toHaveBeenCalledTimes(1);
    expect(drop).not.toHaveBeenCalled();
  });

  it.each([["its own day", "#ticket"], ["outside the days", null], ["a day of something else on the page", "#elsewhere"]])("let go on %s: nothing happens", (_, target) => {
    press();
    moveTo(60, "#inside");
    moveTo(30, target);
    expect(drag.over.value).toBeNull();
    release();
    ticket().click(); // the browser's click for this mouseup
    expect(drop).not.toHaveBeenCalled();
    expect(clicked).not.toHaveBeenCalled();
  });

  it("Escape puts it back, and letting go after that opens nothing", async () => {
    const heard = vi.fn();
    document.addEventListener("keydown", heard);
    press();
    moveTo(60, "#inside");
    document.body.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
    document.removeEventListener("keydown", heard);
    expect([drag.dragged.value, copies(), heard.mock.calls.length]).toEqual([null, 0, 0]);
    await new Promise((r) => setTimeout(r)); // released later, above the ticket itself
    release();
    ticket().click();
    expect(clicked).not.toHaveBeenCalled();
    expect(drop).not.toHaveBeenCalled();
    await new Promise((r) => setTimeout(r));
    ticket().click();
    expect(clicked).toHaveBeenCalledTimes(1); // the next click is one again
  });

  it("goes on when something else loses the focus, and stops when the window does", () => {
    // The ticket clicked before this one: pressing the next takes its focus away.
    ticket().focus();
    press();
    ticket().dispatchEvent(new FocusEvent("blur"));
    moveTo(60, "#inside");
    expect(copies()).toBe(1);
    window.dispatchEvent(new FocusEvent("blur"));
    expect(copies()).toBe(0);
    release();
    expect(drop).not.toHaveBeenCalled();
  });

  it.each([["a finger scrolls", { pointerType: "touch" }], ["the right button", { button: 2 }], ["a new tab", { ctrlKey: true }], ["a new tab on a Mac", { metaKey: true }]])("doesn't drag: %s", (_, over) => {
    press(over);
    moveTo(60, "#inside");
    release();
    expect(copies()).toBe(0);
    expect(drop).not.toHaveBeenCalled();
  });

  it.each([["before it moved", false], ["during the drag", true]])("stops when the button turns out to be up: %s", (_, moving) => {
    press();
    if (moving) moveTo(60, "#inside");
    // No pointerup came: a menu that opened meanwhile, or the right button that was still down.
    window.dispatchEvent(new PointerEvent("pointermove", { clientX: 80, clientY: 10, buttons: moving ? 2 : 0 }));
    expect([copies(), drag.dragged.value]).toEqual([0, null]);
    release();
    expect(drop).not.toHaveBeenCalled();
  });

  it("leaves nothing when the calendar goes away mid-drag", () => {
    press();
    moveTo(60, "#inside");
    wrapper.unmount();
    expect(copies()).toBe(0);
    release();
    expect(drop).not.toHaveBeenCalled();
  });
});
