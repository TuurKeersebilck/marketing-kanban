import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import FieldDialog from "@/components/boards/FieldDialog.vue";
import { customFieldService, type Board, type BoardField, type CustomFieldType } from "@/services/boards";

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  customFieldService: { add: vi.fn(), change: vi.fn(), usage: vi.fn(), remove: vi.fn() },
}));
const success = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error: vi.fn() }) }));

const saved = { id: "b1" } as Board;
const channel: BoardField = {
  key: "f1", isHidden: false, name: "Channel", type: "Dropdown", options: [{ id: "o1", name: "Mail" }, { id: "o2", name: "Web" }, { id: "o3", name: "Print" }],
};
const el = <T extends HTMLElement = HTMLElement>(id: string) => document.querySelector<T>(`[data-testid=${id}]`)!;
const options = () => [...document.querySelectorAll<HTMLInputElement>("[data-testid=field-option]")];
async function type(input: HTMLInputElement, value: string) {
  input.value = value;
  input.dispatchEvent(new Event("input"));
  await flushPromises();
}
async function submit() {
  document.querySelector("form")!.dispatchEvent(new Event("submit", { cancelable: true }));
  await flushPromises();
}

describe("FieldDialog (#197)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(customFieldService.add).mockResolvedValue(saved);
    vi.mocked(customFieldService.change).mockResolvedValue(saved);
    vi.mocked(customFieldService.usage).mockResolvedValue({ tickets: 4, options: [{ id: "o2", tickets: 1 }, { id: "o3", tickets: 3 }] });
  });
  afterEach(() => (document.body.innerHTML = ""));
  async function mountIt(field: BoardField | null = null) {
    const wrapper = mount(FieldDialog, { props: { open: true, boardId: "b1", field }, attachTo: document.body });
    await flushPromises();
    return wrapper;
  }
  const pickType = async (w: Awaited<ReturnType<typeof mountIt>>, t: CustomFieldType) => {
    (w.vm as unknown as { onType: (t: CustomFieldType) => void }).onType(t);
    await flushPromises();
  };

  it("adds a field, after asking for a name", async () => {
    const w = await mountIt();
    await submit();
    expect(document.body.textContent).toContain("Enter a name.");
    expect(customFieldService.add).not.toHaveBeenCalled();

    await type(el<HTMLInputElement>("field-name"), " Budget ");
    await submit();
    expect(customFieldService.add).toHaveBeenCalledWith("b1", "Budget", "Text", []);
    expect(w.emitted("saved")).toEqual([[saved]]);
    expect(w.emitted("update:open")!.at(-1)).toEqual([false]);
    expect(success).toHaveBeenCalledWith("Field Budget added");
    w.unmount();
  });

  it("makes a dropdown's options: Enter goes to the next one, empty rows are left out, doubles are refused", async () => {
    const w = await mountIt();
    await type(el<HTMLInputElement>("field-name"), "Channel");
    await pickType(w, "Dropdown");
    await submit();
    expect(document.body.textContent).toContain("Add at least one option.");

    await type(options()[0]!, "Mail");
    options()[0]!.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
    await flushPromises();
    expect(document.activeElement).toBe(options()[1]);
    await type(options()[1]!, "mail");
    await submit();
    expect(document.body.textContent).toContain("Two options have the same name.");

    await type(options()[1]!, "Web");
    el("field-option-add").click();
    await flushPromises();
    expect(options()).toHaveLength(3);
    await submit();
    expect(customFieldService.add).toHaveBeenCalledWith("b1", "Channel", "Dropdown", ["Mail", "Web"]);
    w.unmount();
  });

  it("sends only what changed, and says what removing an option does", async () => {
    const w = await mountIt(channel);
    expect(el<HTMLButtonElement>("field-type").disabled).toBe(true);
    await type(options()[0]!, "Newsletter");
    const removes = () => [...document.querySelectorAll<HTMLElement>("[data-testid=field-option-remove]")];
    removes()[2]!.click();
    await flushPromises();
    expect(document.activeElement).toBe(options()[1]); // not lost with the row
    expect(el("field-removal").textContent).toContain("Saving empties this field on 3 tickets with Print.");
    removes()[1]!.click();
    await flushPromises();
    expect(el("field-removal").textContent).toContain("3 tickets with Print and 1 ticket with Web.");

    await submit();
    expect(customFieldService.change).toHaveBeenCalledWith("b1", "f1", "Channel", [{ id: "o1", name: "Newsletter" }], ["o3", "o2"]);
    w.unmount();
  });

  it("just closes when nothing changed", async () => {
    const w = await mountIt(channel);
    await submit();
    expect(customFieldService.change).not.toHaveBeenCalled();
    expect(w.emitted("update:open")!.at(-1)).toEqual([false]);
    w.unmount();
  });

  it("shows the server's answer where it belongs and stays open", async () => {
    vi.mocked(customFieldService.add).mockRejectedValueOnce({
      isAxiosError: true, response: { status: 409, data: { code: "FIELD_NAME_TAKEN", message: "Tickets on this board already have a field with that name." } },
    });
    const w = await mountIt();
    await type(el<HTMLInputElement>("field-name"), "Priority");
    await submit();
    expect(document.querySelector("#field-name-error")!.textContent).toContain("already have a field with that name");
    expect(w.emitted("saved")).toBeUndefined();
    await submit(); // again, now it works
    expect(w.emitted("saved")).toHaveLength(1);
    w.unmount();
  });

  it("asks for the board again when the options changed meanwhile", async () => {
    vi.mocked(customFieldService.change).mockRejectedValue({
      isAxiosError: true, response: { status: 400, data: { code: "FIELDS_CHANGED", message: "The options of this field changed in the meantime." } },
    });
    const w = await mountIt(channel);
    await type(options()[0]!, "Newsletter");
    await submit();
    expect(document.querySelector("[role=alert]")!.textContent).toContain("changed in the meantime");
    expect(w.emitted("stale")).toHaveLength(1);
    w.unmount();
  });

  it("hands deleting over", async () => {
    const w = await mountIt(channel);
    el("field-delete").click();
    expect(w.emitted("remove")).toEqual([[channel]]);
    w.unmount();
  });
});
