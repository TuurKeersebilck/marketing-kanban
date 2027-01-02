import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, nextTick, ref } from "vue";
import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { useGrowingList } from "@/composables/useGrowingList";

/** The browser's observer, told by the test whether the end of the list is near. */
class Observer {
  static all: Observer[] = [];
  watching = new Set<Element>();
  constructor(
    readonly tell: IntersectionObserverCallback,
    readonly options: IntersectionObserverInit,
  ) {
    Observer.all.push(this);
  }
  observe(el: Element) {
    this.watching.add(el);
    if (near) queueMicrotask(() => this.say(true));
  }
  unobserve(el: Element) {
    this.watching.delete(el);
  }
  disconnect() {
    this.watching.clear();
  }
  say(isIntersecting: boolean) {
    if (this.watching.size) this.tell([{ isIntersecting } as IntersectionObserverEntry], this as unknown as IntersectionObserver);
  }
}
/** What a new observer finds: the end is near (a short list in a tall box) until this many items are drawn. */
let near = false;

const numbers = (n: number, from = 1) => Array.from({ length: n }, (_, i) => from + i);

describe("useGrowingList (#269)", () => {
  const all = ref<number[]>([]);
  let list: ReturnType<typeof useGrowingList<number>>;
  let wrapper: VueWrapper;
  const drawn = () => wrapper.findAll("li").length;
  const observer = () => Observer.all.at(-1)!;

  function open(items: number[]) {
    all.value = items;
    wrapper = mount(
      defineComponent({
        setup() {
          const end = ref<HTMLElement | null>(null);
          list = useGrowingList(all, () => end.value, { first: 20, step: 20 });
          return () =>
            h("div", { style: "overflow-y: auto", id: "box" }, [
              h("ol", list.shown.value.map((n) => h("li", { key: n }, n))),
              list.hidden.value ? h("button", { ref: end, onClick: list.more }) : null,
            ]);
        },
      }),
      { attachTo: document.body },
    );
  }

  beforeEach(() => {
    near = false;
    Observer.all = [];
    vi.stubGlobal("IntersectionObserver", Observer);
  });
  afterEach(() => {
    wrapper.unmount();
    vi.unstubAllGlobals();
  });

  it("draws a short list whole, without an end to watch", async () => {
    open(numbers(20));
    await flushPromises();
    expect([drawn(), list.hidden.value, Observer.all.length]).toEqual([20, 0, 0]);
  });

  it("draws the first part, and more each time its end comes near the scroll box", async () => {
    open(numbers(50));
    await flushPromises();
    expect([drawn(), list.hidden.value]).toEqual([20, 30]);
    expect(observer().options.root).toBe(wrapper.get("#box").element);
    observer().say(false);
    await flushPromises();
    expect(drawn()).toBe(20);
    observer().say(true);
    await flushPromises();
    expect([drawn(), list.hidden.value]).toEqual([40, 10]);
    observer().say(true);
    await flushPromises();
    expect([drawn(), list.hidden.value]).toEqual([50, 0]);
  });

  it("goes on by itself while the end stays near", async () => {
    near = true;
    open(numbers(100));
    await flushPromises();
    await vi.waitFor(() => expect(drawn()).toBe(100));
  });

  it("stops watching an end that is gone, and watches it again when the list grows past what is drawn", async () => {
    open(numbers(21));
    await flushPromises();
    const first = observer();
    all.value = numbers(20);
    await flushPromises();
    expect(first.watching.size).toBe(0);
    all.value = numbers(30);
    await flushPromises();
    expect(observer()).not.toBe(first);
    expect([observer().watching.size, drawn()]).toEqual([1, 20]);
  });

  it("the button adds more too, and a reset goes back to the first part", async () => {
    open(numbers(50));
    await flushPromises();
    await wrapper.get("button").trigger("click");
    expect(drawn()).toBe(40);
    list.reset();
    await nextTick();
    expect(drawn()).toBe(20);
  });

  describe("written to, by dragging", () => {
    beforeEach(() => open(numbers(50)));

    it("keeps what isn't drawn behind it, in its order", () => {
      list.shown.value = [2, 1, ...numbers(18, 3)];
      expect(all.value).toEqual([2, 1, ...numbers(48, 3)]);
    });

    it("keeps an item dropped here as the last one drawn", () => {
      list.shown.value = [...numbers(20), 99];
      expect(all.value).toEqual([...numbers(20), 99, ...numbers(30, 21)]);
      expect(list.shown.value.at(-1)).toBe(99);
    });

    it("moves the next one up when an item was dragged away", () => {
      list.shown.value = numbers(19, 2);
      expect(all.value).toEqual(numbers(49, 2));
      expect(list.shown.value).toEqual(numbers(20, 2));
    });
  });
});
