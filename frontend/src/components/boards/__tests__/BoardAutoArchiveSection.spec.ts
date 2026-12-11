import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import BoardAutoArchiveSection from "@/components/boards/BoardAutoArchiveSection.vue";
import { boardService } from "@/services/boards";

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { getAutoArchive: vi.fn(), setAutoArchive: vi.fn() },
}));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const settle = async () => {
  await new Promise((r) => setTimeout(r, 300)); // the preview waits a moment for typing to stop
  await flushPromises();
};

describe("BoardAutoArchiveSection", () => {
  beforeEach(() => vi.resetAllMocks());

  it("shows the saved value and what a run would archive", async () => {
    vi.mocked(boardService.getAutoArchive).mockResolvedValue({ days: 14, wouldArchive: 3 });
    const wrapper = mount(BoardAutoArchiveSection, { props: { boardId: "b1" } });
    await flushPromises();

    expect(wrapper.get("[data-testid=auto-archive-mode]").text()).toContain("After some days");
    expect((wrapper.get("[data-testid=auto-archive-days]").element as HTMLInputElement).value).toBe("14");
    expect(wrapper.get("[data-testid=auto-archive-preview]").text()).toContain("would archive 3 tickets");
    expect(wrapper.get("[data-testid=auto-archive-save]").attributes("disabled")).toBeDefined();
  });

  it("previews a new number before saving it, then saves", async () => {
    vi.mocked(boardService.getAutoArchive)
      .mockResolvedValueOnce({ days: 14, wouldArchive: 3 })
      .mockResolvedValueOnce({ days: 14, wouldArchive: 1 });
    vi.mocked(boardService.setAutoArchive).mockResolvedValue({ days: 30, wouldArchive: 1 });
    const wrapper = mount(BoardAutoArchiveSection, { props: { boardId: "b1" } });
    await flushPromises();

    await wrapper.get("[data-testid=auto-archive-days]").setValue("30");
    await flushPromises();
    expect(wrapper.find("[data-testid=auto-archive-preview]").exists()).toBe(false); // not the old count meanwhile
    await settle();
    expect(boardService.getAutoArchive).toHaveBeenLastCalledWith("b1", 30);
    expect(wrapper.get("[data-testid=auto-archive-preview]").text()).toContain("would archive 1 ticket.");

    await wrapper.get("form").trigger("submit");
    await flushPromises();
    expect(boardService.setAutoArchive).toHaveBeenCalledWith("b1", 30);
    expect(success).toHaveBeenCalledWith("Auto-archive saved");
  });

  it("won't save a number outside 1 to 365", async () => {
    vi.mocked(boardService.getAutoArchive).mockResolvedValue({ days: 14, wouldArchive: 0 });
    const wrapper = mount(BoardAutoArchiveSection, { props: { boardId: "b1" } });
    await flushPromises();

    await wrapper.get("[data-testid=auto-archive-days]").setValue("400");
    await settle();
    expect(wrapper.text()).toContain("Choose 1 to 365 days.");
    expect(wrapper.get("[data-testid=auto-archive-save]").attributes("disabled")).toBeDefined();
    await wrapper.get("form").trigger("submit");
    expect(boardService.setAutoArchive).not.toHaveBeenCalled();
    expect(boardService.getAutoArchive).toHaveBeenCalledTimes(1);
  });

  it("starts on Never when it's off", async () => {
    vi.mocked(boardService.getAutoArchive).mockResolvedValue({ days: null, wouldArchive: 0 });
    const wrapper = mount(BoardAutoArchiveSection, { props: { boardId: "b1" } });
    await flushPromises();

    expect(wrapper.get("[data-testid=auto-archive-mode]").text()).toContain("Never");
    expect(wrapper.find("[data-testid=auto-archive-days]").exists()).toBe(false);
  });
});
