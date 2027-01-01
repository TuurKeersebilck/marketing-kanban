import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import QuickJump from "@/components/layout/QuickJump.vue";
import { searchService } from "@/services/search";

const push = vi.fn();
vi.mock("vue-router", () => ({ useRouter: () => ({ push }) }));
vi.mock("@/services/search", async (orig) => ({
  ...(await orig<typeof import("@/services/search")>()),
  searchService: { search: vi.fn(), boardTicketIds: vi.fn() },
}));

const result = (over: object = {}) => ({
  id: "t1", boardId: "b1", boardName: "Social", boardPrefix: "SOC", key: "SOC-012", title: "Launch video",
  columnName: "To Do", isArchived: false, snippet: null, inComment: false, ...over,
});

const settle = async () => {
  await vi.advanceTimersByTimeAsync(250);
  await flushPromises();
};

describe("QuickJump", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.useFakeTimers();
    document.body.innerHTML = "";
  });
  afterEach(() => vi.useRealTimers());

  const mountJump = () => mount(QuickJump, { attachTo: document.body, props: { open: false, "onUpdate:open": () => {} } });

  it("opens with Ctrl+K and with Cmd+K", async () => {
    const wrapper = mountJump();
    window.dispatchEvent(new KeyboardEvent("keydown", { key: "k", ctrlKey: true }));
    expect(wrapper.emitted("update:open")![0]).toEqual([true]);
    window.dispatchEvent(new KeyboardEvent("keydown", { key: "K", metaKey: true }));
    expect(wrapper.emitted("update:open")!.length).toBe(2);
    window.dispatchEvent(new KeyboardEvent("keydown", { key: "k" }));
    expect(wrapper.emitted("update:open")!.length).toBe(2);
    wrapper.unmount();
  });

  it("shows the server's results as they come and opens the chosen one", async () => {
    vi.mocked(searchService.search).mockResolvedValue([
      result(),
      result({ id: "t2", key: "SOC-003", title: "Old plan", isArchived: true, snippet: "…the plan for…" }),
      result({ id: "t3", key: "SOC-004", title: "Reel", snippet: "Ask Marco", inComment: true }),
    ]);
    const wrapper = mount(QuickJump, { attachTo: document.body, props: { open: true } });
    await flushPromises();
    const input = document.querySelector<HTMLInputElement>("[data-testid=quick-jump-input]")!;
    input.value = "soc12";
    input.dispatchEvent(new Event("input"));
    await settle();

    expect(searchService.search).toHaveBeenCalledTimes(1);
    expect(vi.mocked(searchService.search).mock.calls[0]![0]).toBe("soc12");
    // Nothing filtered again on the client: "soc12" isn't in the text.
    expect(document.querySelector("[data-testid=quick-jump-SOC-012]")).not.toBeNull();
    const archived = document.querySelector<HTMLElement>("[data-testid=quick-jump-SOC-003]")!;
    expect(archived.textContent).toContain("Archived");
    const text = (key: string) => document.querySelector(`[data-testid=quick-jump-snippet-${key}]`)?.textContent?.replace(/\s+/g, " ").trim();
    expect(text("SOC-003")).toBe("…the plan for…");
    expect(text("SOC-004")).toBe("Comment: Ask Marco"); // says where it is from (#259)
    expect(text("SOC-012")).toBeUndefined();

    archived.click();
    await flushPromises();
    expect(push).toHaveBeenCalledWith("/b/SOC/archived/SOC-003");
    wrapper.unmount();
  });

  it("opens the best match with Enter right after typing, also when the list changes", async () => {
    vi.mocked(searchService.search)
      .mockResolvedValueOnce([result(), result({ id: "t2", key: "SOC-003" })])
      .mockResolvedValueOnce([result({ id: "t3", key: "SOC-004" }), result({ id: "t2", key: "SOC-003" })]);
    const wrapper = mount(QuickJump, { attachTo: document.body, props: { open: true } });
    await flushPromises();
    const input = document.querySelector<HTMLInputElement>("[data-testid=quick-jump-input]")!;
    const selected = () => [...document.querySelectorAll<HTMLElement>("[data-testid^=quick-jump-SOC][data-highlighted]")].map((e) => e.dataset.testid);
    for (const [text, first] of [["launch", "SOC-012"], ["launch video", "SOC-004"]]) {
      input.value = text!;
      input.dispatchEvent(new Event("input"));
      await settle();
      expect(selected()).toEqual([`quick-jump-${first}`]);
    }
    input.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
    await flushPromises();
    expect(push).toHaveBeenCalledExactlyOnceWith("/b/SOC/SOC-004");
    wrapper.unmount();
  });

  describe("keys while the results are on their way", () => {
    const a = result({ id: "a", key: "SOC-001" }), b = result({ id: "b", key: "SOC-002" }), c = result({ id: "c", key: "SOC-003" });
    const selected = () => document.querySelector<HTMLElement>("[data-testid^=quick-jump-SOC][data-highlighted]")?.dataset.testid;
    const input = () => document.querySelector<HTMLInputElement>("[data-testid=quick-jump-input]")!;
    const type = async (text: string) => {
      input().value = text;
      input().dispatchEvent(new Event("input"));
      await flushPromises();
    };
    const press = async (key: string) => {
      input().dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true }));
      await flushPromises();
    };
    const open = async (...answers: ReturnType<typeof result>[][]) => {
      for (const answer of answers) vi.mocked(searchService.search).mockResolvedValueOnce(answer);
      const wrapper = mount(QuickJump, { attachTo: document.body, props: { open: true } });
      await flushPromises();
      return wrapper;
    };

    it("Enter waits for them and opens the best match", async () => {
      const wrapper = await open([a, b]);
      await type("launch");
      await press("Enter");
      expect(push).not.toHaveBeenCalled();
      await settle();
      expect(push).toHaveBeenCalledExactlyOnceWith("/b/SOC/SOC-001");
      wrapper.unmount();
    });

    it("Enter doesn't open a result of the text before", async () => {
      const wrapper = await open([a, b], [c]);
      await type("launch");
      await settle();
      await type("invoice"); // the list still shows a and b
      await press("Enter");
      expect(push).not.toHaveBeenCalled();
      await settle();
      expect(push).toHaveBeenCalledExactlyOnceWith("/b/SOC/SOC-003");
      wrapper.unmount();
    });

    it("an Enter doesn't count anymore after typing on, or when nothing was found", async () => {
      const wrapper = await open([a], [], [b]);
      await type("lau");
      await press("Enter");
      await type("launch"); // before the answer
      await settle();
      expect(push).not.toHaveBeenCalled();
      await type("nothing");
      await press("Enter");
      await settle();
      await type("launch video");
      await settle();
      expect(push).not.toHaveBeenCalled();
      wrapper.unmount();
    });

    it("a result chosen with the arrows stays chosen while it is there", async () => {
      const wrapper = await open([a, b], [c, b], [c, a]);
      await type("launch");
      await settle();
      await type("launch v");
      await press("ArrowDown");
      expect(selected()).toBe("quick-jump-SOC-002");
      await settle(); // the late answer has it too, in another place
      expect(selected()).toBe("quick-jump-SOC-002");

      await type("launch vi");
      await press("ArrowUp");
      await press("ArrowDown");
      await settle(); // now it is gone
      expect(selected()).toBe("quick-jump-SOC-003");

      await press("ArrowDown");
      await press("Enter");
      expect(push).toHaveBeenCalledExactlyOnceWith("/b/SOC/SOC-001");
      wrapper.unmount();
    });

    it("Enter opens a result chosen with the arrows at once", async () => {
      const wrapper = await open([a, b], [c]);
      await type("launch");
      await settle();
      await type("launch v");
      await press("ArrowDown");
      await press("Enter");
      expect(push).toHaveBeenCalledExactlyOnceWith("/b/SOC/SOC-002");
      wrapper.unmount();
    });
  });

  it("asks once after typing stops and says when nothing matches", async () => {
    vi.mocked(searchService.search).mockResolvedValue([]);
    const wrapper = mount(QuickJump, { attachTo: document.body, props: { open: true } });
    await flushPromises();
    const input = document.querySelector<HTMLInputElement>("[data-testid=quick-jump-input]")!;
    for (const value of ["l", "la", "lau"]) {
      input.value = value;
      input.dispatchEvent(new Event("input"));
      await vi.advanceTimersByTimeAsync(50);
    }
    await settle();

    expect(searchService.search).toHaveBeenCalledTimes(1);
    expect(document.querySelector("[data-testid=quick-jump-empty]")?.textContent).toContain("“lau”");
    wrapper.unmount();
  });

  it("drops the old results when a later search fails", async () => {
    vi.mocked(searchService.search).mockResolvedValueOnce([result()]).mockRejectedValueOnce(new Error("down"));
    const wrapper = mount(QuickJump, { attachTo: document.body, props: { open: true } });
    await flushPromises();
    const input = document.querySelector<HTMLInputElement>("[data-testid=quick-jump-input]")!;
    input.value = "soc";
    input.dispatchEvent(new Event("input"));
    await settle();
    expect(document.querySelector("[data-testid=quick-jump-SOC-012]")).not.toBeNull();

    input.value = "soc1";
    input.dispatchEvent(new Event("input"));
    await settle();
    expect(document.querySelector("[data-testid=quick-jump-SOC-012]")).toBeNull();
    expect(document.querySelector("[role=alert]")).not.toBeNull();
    wrapper.unmount();
  });
});
