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

  it("renames on blur, puts an emptied name back and doesn't save it", async () => {
    vi.mocked(labelService.update).mockResolvedValue({ id: "l1", name: "Videos", color: "Red" });
    const wrapper = mount(BoardLabelsSection, { props: { boardId: "b1" } });
    await flushPromises();
    const input = wrapper.get<HTMLInputElement>("[data-testid=label-name]");

    await input.setValue("   ");
    await input.trigger("blur");
    expect(input.element.value).toBe("Video");
    await input.setValue("Videos");
    await input.trigger("blur");
    await flushPromises();

    expect(labelService.update).toHaveBeenCalledTimes(1);
    expect(labelService.update).toHaveBeenCalledWith("b1", "l1", "Videos", "Red");
  });
});
