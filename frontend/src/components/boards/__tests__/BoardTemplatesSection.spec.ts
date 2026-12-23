import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { defineComponent, h } from "vue";
import BoardTemplatesSection from "@/components/boards/BoardTemplatesSection.vue";
import { descriptionTemplateService, type DescriptionTemplate } from "@/services/descriptionTemplates";

vi.mock("@/services/descriptionTemplates", async (orig) => ({
  ...(await orig<typeof import("@/services/descriptionTemplates")>()),
  descriptionTemplateService: { list: vi.fn(), create: vi.fn(), update: vi.fn(), remove: vi.fn() },
}));
// The real editor has its own tests; here it is a box to type HTML in.
vi.mock("@/components/tickets/DescriptionEditor.vue", () => ({
  __esModule: true,
  default: defineComponent({
    props: ["content"], emits: ["update:content"],
    setup: (props, { emit }) => () => h("textarea", { "data-testid": "editor", value: props.content ?? "", onInput: (e: Event) => emit("update:content", (e.target as HTMLTextAreaElement).value || null) }),
  }),
}));
const [success, error] = [vi.fn(), vi.fn()];
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const newsletter: DescriptionTemplate = { id: "t1", name: "Newsletter", body: "<h2>Goal</h2><ul><li><p>Proofread</p></li></ul>" };
const el = <T extends HTMLElement = HTMLElement>(id: string) => document.querySelector<T>(`[data-testid=${id}]`)!;
async function type(id: string, value: string) {
  const input = el<HTMLInputElement>(id);
  input.value = value;
  input.dispatchEvent(new Event("input"));
  await flushPromises();
}
async function click(id: string) {
  el(id).click();
  await flushPromises();
  if (el("template-dialog")) await vi.waitFor(() => expect(el("editor")).not.toBeNull()); // loaded when first needed
}
async function submit() {
  document.querySelector("form")!.dispatchEvent(new Event("submit", { cancelable: true }));
  await flushPromises();
}

describe("BoardTemplatesSection (#192)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(descriptionTemplateService.list).mockResolvedValue([newsletter]);
  });
  afterEach(() => (document.body.innerHTML = ""));
  async function mountIt() {
    const wrapper = mount(BoardTemplatesSection, { props: { boardId: "b1" }, attachTo: document.body });
    await flushPromises();
    return wrapper;
  }

  it("lists them with a line of their text", async () => {
    const w = await mountIt();
    expect(el("template-row-Newsletter").textContent).toContain("Goal Proofread");
    w.unmount();
  });

  it("adds one, after asking for what is missing", async () => {
    vi.mocked(descriptionTemplateService.list).mockResolvedValueOnce([]);
    vi.mocked(descriptionTemplateService.create).mockResolvedValue(newsletter);
    const w = await mountIt();
    expect(el("templates-none")).not.toBeNull();
    await click("template-add");
    await submit();
    expect(document.body.textContent).toContain("Enter a name.");
    expect(document.body.textContent).toContain("Write the text a description starts with.");

    await type("template-name", " Newsletter ");
    await type("editor", "<h2>Goal</h2>");
    await submit();
    expect(descriptionTemplateService.create).toHaveBeenCalledExactlyOnceWith("b1", "Newsletter", "<h2>Goal</h2>");
    expect(el("template-dialog")).toBeNull();
    expect(el("template-row-Newsletter")).not.toBeNull(); // read again
    w.unmount();
  });

  it("changes one, and keeps the dialog open with what was typed when the name is taken", async () => {
    vi.mocked(descriptionTemplateService.update).mockRejectedValueOnce({
      isAxiosError: true, response: { status: 409, data: { code: "TEMPLATE_NAME_TAKEN", message: "This board already has a description template with that name." } },
    }).mockResolvedValue({ ...newsletter, name: "Mail" });
    const w = await mountIt();
    await click("template-edit");
    expect(el<HTMLInputElement>("template-name").value).toBe("Newsletter");
    expect(el<HTMLTextAreaElement>("editor").value).toBe(newsletter.body);
    await type("template-name", "Campaign");
    await submit();
    expect(document.querySelector("#template-name-error")!.textContent).toContain("already has");
    expect(el<HTMLInputElement>("template-name").value).toBe("Campaign");

    // Escape doesn't throw it away.
    document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
    await flushPromises();
    expect(el("template-dialog")).not.toBeNull();

    await type("template-name", "Mail");
    await submit();
    expect(descriptionTemplateService.update).toHaveBeenLastCalledWith("b1", "t1", "Mail", newsletter.body);
    expect(success).toHaveBeenCalledWith("Template Mail saved");
    w.unmount();
  });

  it("reads the list again when someone else deleted the one being changed", async () => {
    vi.mocked(descriptionTemplateService.update).mockRejectedValue({
      isAxiosError: true, response: { status: 404, data: { code: "TEMPLATE_NOT_FOUND", message: "This description template doesn't exist anymore." } },
    });
    const w = await mountIt();
    await click("template-edit");
    vi.mocked(descriptionTemplateService.list).mockResolvedValue([]);
    await submit();
    expect(document.querySelector("form [role=alert]")!.textContent).toContain("doesn't exist anymore");
    expect(el("templates-none")).not.toBeNull();
    w.unmount();
  });

  it("deletes one after a confirm", async () => {
    vi.mocked(descriptionTemplateService.remove).mockResolvedValue();
    const w = await mountIt();
    await click("template-delete");
    expect(descriptionTemplateService.remove).not.toHaveBeenCalled();
    vi.mocked(descriptionTemplateService.list).mockResolvedValue([]);
    await click("template-delete-confirm");
    expect(descriptionTemplateService.remove).toHaveBeenCalledWith("b1", "t1");
    expect(el("templates-none")).not.toBeNull();
    w.unmount();
  });

  it("can try again when the list didn't load", async () => {
    vi.mocked(descriptionTemplateService.list).mockRejectedValueOnce({ isAxiosError: true });
    const w = await mountIt();
    expect(w.get("[role=alert]").text()).toContain("Can't reach the server");
    await w.get("[role=alert] button").trigger("click");
    await flushPromises();
    expect(el("template-row-Newsletter")).not.toBeNull();
    w.unmount();
  });
});
