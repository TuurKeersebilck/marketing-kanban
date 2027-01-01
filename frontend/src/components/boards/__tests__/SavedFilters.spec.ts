import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { nextTick } from "vue";
import BoardFilterBar from "../BoardFilterBar.vue";
import { NO_FILTERS, pruneFilters, type Filters } from "@/lib/filters";
import { queryClient } from "@/lib/queryClient";
import { savedFilterService, type SavedFilter } from "@/services/savedFilters";

vi.mock("@/services/savedFilters", async (original) => {
  const savedFilterService = { list: vi.fn(), create: vi.fn(), update: vi.fn(), remove: vi.fn() };
  const savedFiltersQuery = (boardId: string) => ({ queryKey: ["saved-filters", boardId], queryFn: () => savedFilterService.list(boardId) });
  return { ...(await original<object>()), savedFilterService, savedFiltersQuery };
});
const success = vi.fn();
const info = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, info, error }) }));

const urgent: SavedFilter = { id: "1", name: "My urgent", query: "assignee=me&priority=Urgent%2CHigh" };
const launch: SavedFilter = { id: "2", name: "Launch", query: "label=l1%2Cgone&q=spring+launch" };
const URGENT: Filters = { ...NO_FILTERS, assignee: ["me"], priority: ["Urgent", "High"] };
const refusal = (code: string, message: string) => Object.assign(new Error(message), { isAxiosError: true, response: { status: 409, data: { code, message } } });

let wrapper: VueWrapper;
/** The bar as on the board: what it asks for becomes its filters. */
async function open(saved: SavedFilter[] = [urgent, launch], filters: Filters = NO_FILTERS) {
  vi.mocked(savedFilterService.list).mockResolvedValue(saved);
  const prune = (f: Filters) => pruneFilters(f, { labelIds: new Set(["l1"]), personIds: new Set(["ann"]), userId: "ann" });
  wrapper = mount(BoardFilterBar, {
    attachTo: document.body,
    props: { filters, people: [], labels: [], userId: "ann", saved: { boardId: "b1", prune }, onChange: (next: Filters) => wrapper.setProps({ filters: next }) },
  });
  await settle();
}
async function settle() {
  await flushPromises();
  await new Promise((r) => setTimeout(r));
  await nextTick();
}
const el = <T extends HTMLElement = HTMLElement>(id: string) => document.body.querySelector<T>(`[data-testid="${id}"]`);
async function click(target: HTMLElement | null) {
  target!.click();
  await settle();
}
async function type(id: string, value: string) {
  const input = el<HTMLInputElement>(id)!;
  input.value = value;
  input.dispatchEvent(new Event("input"));
  await settle();
}
async function submit(id: string) {
  el(id)!.closest("form")!.dispatchEvent(new Event("submit", { cancelable: true }));
  await settle();
}
async function openMenu() {
  await wrapper.get("[data-testid=saved-filters]").trigger("keydown", { key: "Enter" }); // happy-dom: the keyboard path
  await settle();
}
const now = () => wrapper.props("filters" as never) as Filters;
const chip = () => wrapper.get("[data-testid=saved-filters]").text();

describe("Saved filters (#261)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    queryClient.clear();
  });
  afterEach(() => wrapper.unmount());

  it("isn't there without saved filters, and Save only with filters on", async () => {
    await open([]);
    expect(el("saved-filters") ?? el("filter-save")).toBeNull();
    await wrapper.setProps({ filters: URGENT });
    expect(el("filter-save")).not.toBeNull();
    expect(el("saved-filters")).toBeNull();
  });

  it("turns one on in place of what is on, and off again", async () => {
    await open([urgent, launch], { ...NO_FILTERS, due: ["week"], q: "old" });
    expect(chip()).toBe("Saved");
    await openMenu();
    await click(el("saved-filter-My urgent"));
    expect(now()).toEqual(URGENT);
    expect(chip()).toBe("My urgent");
    expect(el("filter-save")).toBeNull(); // nothing new to save
    await openMenu();
    expect(el("saved-filter-My urgent")!.getAttribute("aria-checked")).toBe("true");
    expect(el("saved-filter-Launch")!.getAttribute("aria-checked")).toBe("false");
    await click(el("saved-filter-My urgent"));
    expect(now()).toEqual(NO_FILTERS);
  });

  it("shows which one is on, in whatever order it was chosen, until a filter changes", async () => {
    await open([urgent], { ...URGENT, priority: ["High", "Urgent"] });
    expect(chip()).toBe("My urgent");
    await wrapper.get("[data-testid=filter-mine]").trigger("click");
    await settle();
    expect(chip()).toBe("Saved");
    expect(el("filter-save")).not.toBeNull();
  });

  it("skips a label that is gone, and says so when nothing is left", async () => {
    await open([launch, { id: "3", name: "Old label", query: "label=gone" }]);
    await openMenu();
    await click(el("saved-filter-Launch"));
    expect(now()).toEqual({ ...NO_FILTERS, label: ["l1"], q: "spring launch" });
    await openMenu();
    await click(el("saved-filter-Old label"));
    expect(now()).toEqual(NO_FILTERS);
    expect(info).toHaveBeenCalledWith('Nothing left of "Old label"', expect.stringContaining("every ticket"));
  });

  it("saves the filters under a name", async () => {
    await open([], { ...URGENT, q: "a & b" });
    await click(el("filter-save"));
    expect(document.activeElement).toBe(el("save-filter-name"));
    expect(el<HTMLInputElement>("save-filter-name")!.value).toBe("");
    await submit("save-filter-name");
    expect(el("save-filter-note")!.textContent).toBe("Enter a name.");
    vi.mocked(savedFilterService.create).mockImplementation(async (_, name, query) => ({ id: "9", name, query }));
    await type("save-filter-name", " Mine ");
    await submit("save-filter-name");
    expect(savedFilterService.create).toHaveBeenCalledExactlyOnceWith("b1", "Mine", "assignee=me&priority=Urgent%2CHigh&q=a+%26+b");
    expect(el("save-filter-dialog")).toBeNull();
    expect(chip()).toBe("Mine");
    expect(success).toHaveBeenCalledWith('"Mine" saved');
  });

  it("updates the one that was on, or makes another under a new name", async () => {
    await open();
    await openMenu();
    await click(el("saved-filter-My urgent"));
    await wrapper.setProps({ filters: { ...URGENT, due: ["week"] } });
    await click(el("filter-save"));
    expect(el<HTMLInputElement>("save-filter-name")!.value).toBe("My urgent");
    expect(el("save-filter-note")!.textContent).toContain('replaces the filters you saved as "My urgent"');
    expect(el("save-filter-submit")!.textContent!.trim()).toBe("Update");
    await type("save-filter-name", "This week");
    expect(el("save-filter-submit")!.textContent!.trim()).toBe("Save");
    await type("save-filter-name", "MY URGENT");
    vi.mocked(savedFilterService.update).mockImplementation(async (_, id, change) => ({ ...urgent, id, ...change }));
    await submit("save-filter-name");
    expect(savedFilterService.update).toHaveBeenCalledExactlyOnceWith("b1", "1", { query: "assignee=me&priority=Urgent%2CHigh&due=week" });
    expect(savedFilterService.create).not.toHaveBeenCalled();
    expect(chip()).toBe("My urgent");
  });

  it("suggests no name once the filters were cleared", async () => {
    await open();
    await openMenu();
    await click(el("saved-filter-My urgent"));
    await wrapper.get("[data-testid=filter-clear]").trigger("click");
    await settle();
    await wrapper.setProps({ filters: { ...NO_FILTERS, due: ["week"] } });
    await click(el("filter-save"));
    expect(el<HTMLInputElement>("save-filter-name")!.value).toBe("");
  });

  it("keeps the dialog open with the reason when saving is refused", async () => {
    await open([], URGENT);
    await click(el("filter-save"));
    await type("save-filter-name", "One more");
    vi.mocked(savedFilterService.create).mockRejectedValue(refusal("FILTER_LIMIT", "You can save at most 20 filters on a board. Delete one first."));
    await submit("save-filter-name");
    expect(el("save-filter-note")!.textContent).toContain("at most 20");
    await type("save-filter-name", "One");
    expect(el("save-filter-note")!.textContent!.trim()).toBe("");
  });

  it("looks again after a refusal: it can be changed or deleted on another device", async () => {
    await open([urgent], { ...URGENT, due: ["week"] });
    await click(el("filter-save"));
    // Made on a phone in the meantime.
    vi.mocked(savedFilterService.create).mockRejectedValue(refusal("FILTER_NAME_TAKEN", "You already have a saved filter with this name on this board."));
    vi.mocked(savedFilterService.list).mockResolvedValue([launch, urgent]);
    await type("save-filter-name", "Launch");
    await submit("save-filter-name");
    expect(el("save-filter-submit")!.textContent!.trim()).toBe("Update");
    // And deleted there again.
    vi.mocked(savedFilterService.update).mockRejectedValue(refusal("FILTER_NOT_FOUND", "This saved filter doesn't exist anymore."));
    vi.mocked(savedFilterService.list).mockResolvedValue([urgent]);
    await submit("save-filter-name");
    expect(el("save-filter-note")!.textContent).toContain("doesn't exist anymore");
    expect(el("save-filter-submit")!.textContent!.trim()).toBe("Save");

    vi.mocked(savedFilterService.remove).mockRejectedValue(refusal("FILTER_NOT_FOUND", "This saved filter doesn't exist anymore."));
    vi.mocked(savedFilterService.list).mockResolvedValue([]);
    await click([...el("save-filter-dialog")!.querySelectorAll("button")].find((b) => b.textContent!.trim() === "Cancel")!);
    await openMenu();
    await click(el("saved-filters-manage"));
    await click(document.body.querySelector<HTMLElement>("[aria-label='Delete My urgent']"));
    await click(el("delete-filter-confirm"));
    await settle();
    expect(el("manage-filters-dialog") ?? el("saved-filters")).toBeNull();
  });

  it("renames and deletes", async () => {
    await open();
    await openMenu();
    await click(el("saved-filters-manage"));
    await click(document.body.querySelector<HTMLElement>("[aria-label='Rename Launch']"));
    expect(document.activeElement).toBe(el("rename-filter-name"));
    vi.mocked(savedFilterService.update).mockRejectedValueOnce(refusal("FILTER_NAME_TAKEN", "You already have a saved filter with this name on this board."));
    await type("rename-filter-name", "my urgent");
    await submit("rename-filter-name");
    expect(el("manage-filters-dialog")!.textContent).toContain("You already have a saved filter with this name");
    vi.mocked(savedFilterService.update).mockResolvedValueOnce({ ...launch, name: "Spring" });
    await type("rename-filter-name", "Spring");
    await submit("rename-filter-name");
    expect(savedFilterService.update).toHaveBeenLastCalledWith("b1", "2", { name: "Spring" });
    expect(document.activeElement).toBe(document.body.querySelector("[aria-label='Rename Spring']"));

    await click(document.body.querySelector<HTMLElement>("[aria-label='Delete Spring']"));
    expect(savedFilterService.remove).not.toHaveBeenCalled(); // asks first
    await click(el("delete-filter-confirm"));
    expect(savedFilterService.remove).toHaveBeenCalledExactlyOnceWith("b1", "2");
    expect(el("manage-filters-dialog")!.textContent).not.toContain("Spring");
    await click(document.body.querySelector<HTMLElement>("[aria-label='Delete My urgent']"));
    await click(el("delete-filter-confirm"));
    expect(el("manage-filters-dialog") ?? el("saved-filters")).toBeNull(); // none left
    await settle();
    expect(document.activeElement).toBe(el("filter-search"));
  });

  it("has nothing of this on the calendar of all boards", async () => {
    wrapper = mount(BoardFilterBar, { props: { filters: URGENT, people: [], labels: [], boards: [] } });
    await settle();
    expect(wrapper.find("[data-testid=filter-save]").exists() || wrapper.find("[data-testid=saved-filters]").exists()).toBe(false);
    expect(savedFilterService.list).not.toHaveBeenCalled();
  });
});
