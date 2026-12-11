import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import BoardLabelsSection from "@/components/boards/BoardLabelsSection.vue";
import { labelService } from "@/services/labels";

vi.mock("@/services/labels", async (orig) => ({
  ...(await orig<typeof import("@/services/labels")>()),
  labelService: { list: vi.fn(), create: vi.fn(), update: vi.fn(), remove: vi.fn() },
}));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const taken = {
  isAxiosError: true,
  response: { status: 409, data: { code: "LABEL_NAME_TAKEN", message: 'This board already has a label called "video".' } },
};

describe("BoardLabelsSection", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(labelService.list).mockResolvedValue([{ id: "l1", name: "Video", color: "Red" }]);
  });

  it("adds a label in name order and shows a taken name next to the field", async () => {
    vi.mocked(labelService.create)
      .mockResolvedValueOnce({ id: "l2", name: "Blog", color: "Blue" })
      .mockRejectedValueOnce(taken);
    // After each change the list is read again, in the server's order.
    vi.mocked(labelService.list)
      .mockResolvedValueOnce([{ id: "l1", name: "Video", color: "Red" }])
      .mockResolvedValue([{ id: "l2", name: "Blog", color: "Blue" }, { id: "l1", name: "Video", color: "Red" }]);
    const wrapper = mount(BoardLabelsSection, { props: { boardId: "b1" } });
    await flushPromises();

    await wrapper.get("[data-testid=new-label-name]").setValue("  Blog ");
    await wrapper.get("[data-testid=add-label-form]").trigger("submit");
    await flushPromises();
    expect(labelService.create).toHaveBeenCalledWith("b1", "Blog", "Blue");
    expect(wrapper.findAll("li").map((li) => li.attributes("data-testid"))).toEqual(["label-row-Blog", "label-row-Video"]);

    await wrapper.get("[data-testid=new-label-name]").setValue("video");
    await wrapper.get("[data-testid=add-label-form]").trigger("submit");
    await flushPromises();
    expect(wrapper.get("[data-testid=new-label-error]").text()).toContain("already has a label");
    expect(error).not.toHaveBeenCalled();
  });

  it("sends a colour picked right after a rename with the new name", async () => {
    let finishRename!: (l: { id: string; name: string; color: "Red" }) => void;
    vi.mocked(labelService.update)
      .mockImplementationOnce(() => new Promise((r) => (finishRename = r)))
      .mockResolvedValueOnce({ id: "l1", name: "Videos", color: "Green" });
    const wrapper = mount(BoardLabelsSection, { props: { boardId: "b1" } });
    await flushPromises();
    vi.mocked(labelService.list).mockResolvedValue([{ id: "l1", name: "Videos", color: "Red" }]);
    const vm = wrapper.vm as unknown as { saveColor: (id: string, c: string) => void };

    const input = wrapper.get<HTMLInputElement>("[data-testid=label-name]");
    await input.setValue("Videos");
    await input.trigger("blur");
    vm.saveColor("l1", "Green");
    await flushPromises();
    expect(labelService.update).toHaveBeenCalledTimes(1); // the colour waits for the rename
    finishRename({ id: "l1", name: "Videos", color: "Red" });
    await flushPromises();

    expect(vi.mocked(labelService.update).mock.calls[1]).toEqual(["b1", "l1", "Videos", "Green"]);
  });

  it("says when the list can't load instead of claiming there are no labels", async () => {
    vi.mocked(labelService.list).mockRejectedValue({ isAxiosError: true, response: { status: 500, data: { message: "Something went wrong." } } });
    const wrapper = mount(BoardLabelsSection, { props: { boardId: "b1" } });
    await flushPromises();

    expect(wrapper.find("[data-testid=labels-error]").exists()).toBe(true);
    expect(wrapper.find("[data-testid=no-labels]").exists()).toBe(false);
    expect(wrapper.find("[data-testid=add-label-form]").exists()).toBe(false);
  });

  it("renames on blur, puts an emptied name back and doesn't save it", async () => {
    vi.mocked(labelService.update).mockResolvedValue({ id: "l1", name: "Videos", color: "Red" });
    const wrapper = mount(BoardLabelsSection, { props: { boardId: "b1" } });
    await flushPromises();
    const input = wrapper.get<HTMLInputElement>("[data-testid=label-name]");

    await input.setValue("   ");
    await input.trigger("blur");
    expect(input.element.value).toBe("Video");
    await input.setValue("Video  ");
    await input.trigger("blur");
    expect(input.element.value).toBe("Video"); // no change: trimmed back, nothing sent
    await input.setValue("Videos");
    await input.trigger("blur");
    await flushPromises();

    expect(labelService.update).toHaveBeenCalledTimes(1);
    expect(labelService.update).toHaveBeenCalledWith("b1", "l1", "Videos", "Red");
  });
});
