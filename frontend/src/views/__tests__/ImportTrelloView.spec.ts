import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { AxiosError, AxiosHeaders } from "axios";
import { QueryClient, VueQueryPlugin } from "@tanstack/vue-query";
import ImportTrelloView from "@/views/ImportTrelloView.vue";
import { routes } from "@/router";
import { useWorkspaceStore } from "@/stores/workspace";
import { IMPORT_MAX_BYTES, importService, type TrelloNotes, type TrelloPreview } from "@/services/imports";
import { lookupUsers } from "@/services/users";

vi.mock("@/services/imports", async (orig) => ({
  ...(await orig<typeof import("@/services/imports")>()),
  importService: { previewTrello: vi.fn(), trello: vi.fn() },
}));
vi.mock("@/services/users", async (orig) => ({ ...(await orig<typeof import("@/services/users")>()), lookupUsers: vi.fn() }));

const none: TrelloNotes = {
  fromArchivedLists: 0, templates: 0, shortenedTitles: 0, labelsLeftOut: 0, files: 0, withCustomFields: 0, dueDatesDone: 0, olderCommentsMissing: false,
};
const preview: TrelloPreview = {
  name: "Spring campaign", tickets: 12, archived: 1, comments: 3, labels: 2, notes: { ...none, files: 2, dueDatesDone: 4 }, // one of them in an archived list
  lists: [
    { id: "l1", name: "Ideas", cards: 1, suggested: "Backlog", dueDatesDone: 0 },
    { id: "l2", name: "To do", cards: 8, suggested: "Unstarted", dueDatesDone: 3 },
    { id: "l3", name: "Klaar", cards: 3, suggested: "Done", dueDatesDone: 2 },
  ],
  members: [{ id: "m1", name: "Robert", cards: 4, comments: 0 }, { id: "m2", name: "Carol", cards: 0, comments: 1 }],
};
const board = { id: "b1", name: "Spring", subtitle: null, prefix: "SPR", isArchived: false, prefixLocked: true, fields: [], columns: [], permissions: [] };
const refusal = (code: string, message: string, errors?: Record<string, string[]>) =>
  new AxiosError("no", "ERR", undefined, undefined, { status: 400, data: { code, message, errors }, statusText: "", headers: {}, config: { headers: new AxiosHeaders() } });

let wrapper: VueWrapper;
async function open() {
  const pinia = createPinia();
  setActivePinia(pinia);
  const router = createRouter({ history: createMemoryHistory(), routes });
  wrapper = mount(ImportTrelloView, {
    global: { plugins: [pinia, router, [VueQueryPlugin, { queryClient: new QueryClient({ defaultOptions: { queries: { retry: false } } }) }]] }, attachTo: document.body,
  });
  await flushPromises();
}
const exported = new File(["{}"], "board.json", { type: "application/json" });
async function choose(file = exported) {
  const input = wrapper.get<HTMLInputElement>("[data-testid=import-file]");
  Object.defineProperty(input.element, "files", { value: [file], configurable: true });
  await input.trigger("change");
  await flushPromises();
}
const submit = async () => {
  await wrapper.get("[data-testid=import-form]").trigger("submit");
  await flushPromises();
};
/** The choices are Selects: their value is set as the component reports it. */
const choice = (id: string) => wrapper.findAllComponents({ name: "Select" }).find((s) => s.find(`[data-testid=import-list-${id}]`).exists())!;

describe("ImportTrelloView", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(importService.previewTrello).mockResolvedValue(preview);
    vi.mocked(importService.trello).mockResolvedValue({ ...preview, board, shortenedTexts: 1 });
    vi.mocked(lookupUsers).mockResolvedValue([{ id: "u1", displayName: "Bob", email: "bob@example.test" }]);
  });
  afterEach(() => wrapper.unmount());

  it("shows what comes along, and sends the file again with the choices", async () => {
    await open();
    await choose();
    expect(document.activeElement?.tagName).toBe("H1");
    expect(wrapper.get("[data-testid=import-counts]").text()).toBe("12 tickets, 1 archived ticket, 3 comments and 2 labels.");
    expect(wrapper.get("[data-testid=import-notes]").text()).toContain("2 files");
    expect(wrapper.text()).toContain("4 cards");
    expect(wrapper.text()).toContain("reminders about due dates");
    expect(wrapper.text()).not.toContain("0 comments");
    expect(wrapper.get("[data-testid=import-submit]").text()).toBe("Import 13 tickets");
    expect(wrapper.get<HTMLInputElement>("[data-testid=board-prefix]").element.value).toBe("SC");

    await wrapper.get("[data-testid=import-member-m1] button").trigger("click");
    await flushPromises();
    await vi.waitFor(() => expect(document.querySelector("[data-testid=person-u1]")).not.toBeNull());
    document.querySelector<HTMLElement>("[data-testid=person-u1]")!.click();
    await flushPromises();
    expect(wrapper.get("[data-testid=import-member-m1]").text()).toContain("Bob");
    await submit();

    expect(importService.trello).toHaveBeenCalledWith(exported, {
      name: "Spring campaign", prefix: "SC", members: [{ memberId: "m1", userId: "u1" }],
      columns: [{ listId: "l1", category: "Backlog" }, { listId: "l2", category: "Unstarted" }, { listId: "l3", category: "Done" }],
    });
    expect(wrapper.get("h1").text()).toBe("Your board is ready");
    expect(wrapper.get("[data-testid=import-result]").text()).toContain("1 description or comment: too long, so the end or the formatting is missing.");
    expect(wrapper.get("[data-testid=import-open]").attributes("href")).toBe("/b/SPR");
    expect(useWorkspaceStore().boards.map((b) => b.prefix)).toEqual(["SPR"]);
  });

  it("accepts one backlog, and says what the board gets when a list for it is missing", async () => {
    await open();
    await choose();
    expect(wrapper.text()).not.toContain("the board gets");
    choice("l2").vm.$emit("update:modelValue", "Backlog");
    await flushPromises();
    expect(wrapper.find("[data-testid=import-two-backlogs]").exists()).toBe(true);
    expect(wrapper.get("[data-testid=import-submit]").attributes("disabled")).toBeDefined();
    expect(wrapper.get("[data-testid=import-blocked]").text()).toContain("Only one list can be the backlog");
    await submit();
    expect(importService.trello).not.toHaveBeenCalled();

    for (const id of ["l1", "l2", "l3"]) choice(id).vm.$emit("update:modelValue", "Started");
    await flushPromises();
    expect(wrapper.text()).toContain("No list is the backlog: the board gets an empty one.");
    expect(wrapper.text()).toContain("No list is done: the board gets a Done column at the end.");
  });

  it("counts the due dates that don't come along for the lists as they are chosen", async () => {
    await open();
    await choose();
    const notes = () => wrapper.get("[data-testid=import-notes]").text();
    expect(notes()).toContain("4 cards ticked as complete");
    choice("l2").vm.$emit("update:modelValue", "Done");
    await flushPromises();
    expect(notes()).toContain("1 card ticked as complete");
    choice("l3").vm.$emit("update:modelValue", "Started");
    await flushPromises();
    expect(notes()).toContain("3 cards ticked as complete");
  });

  it("opens the list of people with an empty search, also when someone is chosen", async () => {
    // As the server does: only who matches. The picker once searched for its own value ("nobody", an id).
    vi.mocked(lookupUsers).mockImplementation(async (q) => [{ id: "u1", displayName: "Bob", email: "bob@example.test" }].filter((u) => u.displayName.includes(q)));
    await open();
    await choose();
    const trigger = wrapper.get("[data-testid=import-member-m1] button");
    const box = () => document.querySelector<HTMLInputElement>("[data-testid=person-search]");
    for (const chosen of ["Nobody", "Bob"]) {
      expect(trigger.text()).toContain(chosen);
      await trigger.trigger("click");
      await vi.waitFor(() => expect(document.querySelector("[data-testid=person-u1]")).not.toBeNull());
      expect(box()!.value).toBe("");
      document.querySelector<HTMLElement>("[data-testid=person-u1]")!.click();
      await vi.waitFor(() => expect(box()).toBeNull());
    }
    expect(vi.mocked(lookupUsers).mock.calls.map(([q]) => q)).toEqual([""]);
  });

  it("doesn't choose someone from the list before, with Enter before the answer is there", async () => {
    const everyone = ["Bob", "Zoe"].map((displayName) => ({ id: displayName, displayName, email: "" }));
    let answer = () => {};
    vi.mocked(lookupUsers).mockImplementation(async (q) => {
      if (q) await new Promise<void>((resolve) => (answer = resolve));
      return everyone.filter((u) => u.displayName.includes(q));
    });
    await open();
    await choose();
    const trigger = wrapper.get("[data-testid=import-member-m1] button");
    await trigger.trigger("click");
    await vi.waitFor(() => expect(document.querySelector("[data-testid=person-Bob]")).not.toBeNull());
    const box = document.querySelector<HTMLInputElement>("[data-testid=person-search]")!;
    const enter = async () => {
      box.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
      await flushPromises();
    };
    box.value = "Zo";
    box.dispatchEvent(new Event("input", { bubbles: true }));
    await flushPromises();
    await enter(); // still waiting for the next letter
    await vi.waitFor(() => expect(lookupUsers).toHaveBeenCalledWith("Zo"));
    await enter(); // asked, no answer yet
    expect(trigger.text()).toBe("Nobody");
    expect(document.querySelector("[data-testid=person-search]")).not.toBeNull();
    answer();
    await vi.waitFor(() => expect(document.querySelector("[data-testid=person-Bob]")).toBeNull());
    await flushPromises();
    await enter();
    expect(trigger.text()).toContain("Zoe");
  });

  it("starts with who is chosen, so Enter right after opening changes nothing", async () => {
    vi.mocked(lookupUsers).mockResolvedValue(["Ann", "Bob"].map((displayName) => ({ id: displayName, displayName, email: "" })));
    await open();
    await choose();
    const trigger = wrapper.get("[data-testid=import-member-m1] button");
    const options = () => [...document.querySelectorAll("[role=option]")].map((o) => o.getAttribute("data-testid"));
    await trigger.trigger("click");
    await vi.waitFor(() => expect(options()).toEqual(["person-nobody", "person-Ann", "person-Bob"]));
    document.querySelector<HTMLElement>("[data-testid=person-Bob]")!.click();
    await vi.waitFor(() => expect(options()).toEqual([]));
    await trigger.trigger("click");
    await vi.waitFor(() => expect(options()).toEqual(["person-Bob", "person-nobody", "person-Ann"]));
    document.querySelector<HTMLElement>("[data-testid=person-nobody]")!.click();
    await flushPromises();
    expect(trigger.text()).toBe("Nobody");
  });

  it("says it when the people can't be loaded", async () => {
    vi.mocked(lookupUsers).mockRejectedValue(new Error("down"));
    await open();
    await choose();
    await wrapper.get("[data-testid=import-member-m1] button").trigger("click");
    await vi.waitFor(() => expect(document.querySelector("[data-testid=person-error]")?.textContent).toContain("couldn't be loaded"));
    expect(document.body.textContent).not.toContain("Nobody found");
  });

  it("says why a file can't be read, and doesn't send one that is too large", async () => {
    vi.mocked(importService.previewTrello).mockRejectedValue(refusal("IMPORT_NOT_TRELLO", "This isn't an export of a Trello board."));
    await open();
    await choose();
    expect(wrapper.get("[data-testid=import-read-error]").text()).toBe("This isn't an export of a Trello board.");
    vi.mocked(importService.previewTrello).mockClear();
    await choose(Object.defineProperty(new File([""], "x.json"), "size", { value: IMPORT_MAX_BYTES + 1 }));
    expect(wrapper.get("[data-testid=import-read-error]").text()).toContain("larger than 25 MB");
    expect(importService.previewTrello).not.toHaveBeenCalled();
  });

  it("keeps the choices when the import is refused, and says it in the right place", async () => {
    await open();
    await choose();
    vi.mocked(importService.trello).mockRejectedValueOnce(refusal("PREFIX_TAKEN", "Another board already uses the prefix SC."));
    await submit();
    expect(wrapper.get("[data-testid=prefix-error]").text()).toContain("already uses");
    expect(wrapper.find("[data-testid=import-error]").exists()).toBe(false);
    expect(document.activeElement).toBe(wrapper.get("[data-testid=board-prefix]").element);
    vi.mocked(importService.trello).mockRejectedValueOnce(refusal("VALIDATION_FAILED", "Some fields are invalid.", { members: ["Someone you chose can't be added any more."] }));
    await submit();
    expect(wrapper.get("[data-testid=import-error]").text()).toBe("Someone you chose can't be added any more.");
    expect(wrapper.find("[data-testid=import-form]").exists()).toBe(true);
  });

  it("needs a name and a prefix first", async () => {
    await open();
    await choose();
    await wrapper.get("[data-testid=board-name]").setValue(" ");
    await submit();
    expect(wrapper.text()).toContain("Enter a name.");
    expect(document.activeElement).toBe(wrapper.get("[data-testid=board-name]").element);
    expect(importService.trello).not.toHaveBeenCalled();
  });

  it("starts again with another file", async () => {
    await open();
    await choose();
    await wrapper.get("[data-testid=board-prefix]").setValue("OLD");
    await wrapper.findAll("button").find((b) => b.text() === "Choose another file")!.trigger("click");
    await flushPromises();
    vi.mocked(importService.previewTrello).mockResolvedValue({ ...preview, name: "Autumn plan", members: [], notes: none });
    await choose();
    expect(wrapper.get<HTMLInputElement>("[data-testid=board-prefix]").element.value).toBe("AP");
    expect(wrapper.find("[data-testid=import-notes]").exists()).toBe(false);
  });
});
