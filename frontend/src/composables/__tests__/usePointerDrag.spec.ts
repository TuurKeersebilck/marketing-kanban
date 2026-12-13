import { afterEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, ref } from "vue";
import { mount, type VueWrapper } from "@vue/test-utils";
import { useActiveDrag } from "@/composables/usePointerDrag";

describe("useActiveDrag (#143)", () => {
  const active = ref(false);
  let wrapper: VueWrapper;
  const start = () => (wrapper = mount(defineComponent({ setup: () => (useActiveDrag(active), () => h("div")) })));
  afterEach(() => {
    wrapper.unmount();
    active.value = false;
    vi.useRealTimers();
  });

  it("puts the closed-hand class on the page while a drag runs, and removes it after", () => {
    start();
    expect(document.documentElement.classList.contains("is-dragging")).toBe(false);
    active.value = true;
    expect(document.documentElement.classList.contains("is-dragging")).toBe(true);
    active.value = false;
    expect(document.documentElement.classList.contains("is-dragging")).toBe(false);
  });

  it("drops the class when the board goes away mid-drag", () => {
    start();
    active.value = true;
    wrapper.unmount();
    expect(document.documentElement.classList.contains("is-dragging")).toBe(false);
    wrapper = mount(defineComponent({ render: () => h("div") })); // for afterEach
  });

  it("swallows the click that follows the drop, but not a later one", () => {
    vi.useFakeTimers();
    start();
    const button = document.body.appendChild(document.createElement("button"));
    const clicked = vi.fn();
    button.addEventListener("click", clicked);

    active.value = true;
    active.value = false; // the drop
    button.click(); // the mouseup's click, same task
    expect(clicked).not.toHaveBeenCalled();

    vi.runAllTimers(); // next task
    button.click();
    expect(clicked).toHaveBeenCalledTimes(1);
    button.remove();
  });

  it("swallows nothing when no drag ended", () => {
    start();
    const button = document.body.appendChild(document.createElement("button"));
    const clicked = vi.fn();
    button.addEventListener("click", clicked);
    button.click();
    expect(clicked).toHaveBeenCalledTimes(1);
    button.remove();
  });
});
