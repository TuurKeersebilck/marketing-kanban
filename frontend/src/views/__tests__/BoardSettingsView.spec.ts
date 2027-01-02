import { describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { ref } from "vue";
import BoardSettingsView from "@/views/BoardSettingsView.vue";
import { boardService, type Board, type BoardPermission } from "@/services/boards";
import { useWorkspaceStore } from "@/stores/workspace";

const board = ref<Board | null>(null);
const push = vi.fn();
vi.mock("vue-router", () => ({
  useRoute: () => ({ params: { prefix: "SOC" }, fullPath: "/b/SOC/settings" }),
  useRouter: () => ({ replace: vi.fn(), push }),
  RouterLink: { template: "<a><slot /></a>" },
}));
vi.mock("@/composables/useBoard", () => ({
  useBoard: () => ({
    board,
    loading: ref(false),
    notFound: ref(false),
    error: ref(null),
    load: vi.fn(),
    apply: (b: Board) => (board.value = b),
    can: (p: BoardPermission) => board.value?.permissions.includes(p) ?? false,
  }),
}));
vi.mock("@/composables/usePageTitle", () => ({ usePageTitle: vi.fn() }));
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success: vi.fn(), error: vi.fn() }) }));

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { remove: vi.fn(), list: vi.fn(), update: vi.fn() },
}));

function mountWith(permissions: BoardPermission[], prefixLocked = false, isArchived = false) {
  setActivePinia(createPinia());
  board.value = { id: "b1", name: "Social", subtitle: null, prefix: "SOC", isArchived, fields: [], prefixLocked, permissions, columns: [] };
  return mount(BoardSettingsView, {
    global: { stubs: { BoardColumnsSection: true, BoardMembersSection: true, BoardLabelsSection: true, RouterLink: { props: ["to"], template: "<a :href='to'><slot /></a>" } } },
    attachTo: document.body,
  });
}
const inBody = <T extends HTMLElement = HTMLElement>(selector: string) => document.querySelector<T>(selector);
async function type(selector: string, value: string) {
  const input = inBody<HTMLInputElement>(selector)!;
  input.value = value;
  input.dispatchEvent(new Event("input"));
  await flushPromises();
}

describe("BoardSettingsView delete (#172)", () => {
  it("is there only with BoardDelete, which the server gives only on an archived board", () => {
    expect(mountWith(["BoardView", "BoardArchive"], false, true).find("[data-testid=board-delete]").exists()).toBe(false);
    const archived = mountWith(["BoardView", "BoardArchive", "BoardDelete"], false, true);
    expect(archived.find("[data-testid=board-delete]").exists()).toBe(true);
    archived.unmount();
  });

  it("deletes only once the board's name is typed, then goes to the archived boards", async () => {
    vi.mocked(boardService.remove).mockResolvedValue();
    const wrapper = mountWith(["BoardView", "BoardArchive", "BoardDelete"], false, true);
    useWorkspaceStore().upsertBoard({ id: "b1", name: "Social", prefix: "SOC", isArchived: true });

    await wrapper.get("[data-testid=delete-board]").trigger("click");
    await flushPromises();
    const confirm = () => inBody<HTMLButtonElement>("[data-testid=confirm-delete]")!;
    expect(confirm().disabled).toBe(true);
    await type("[data-testid=delete-board-name]", "social");
    expect(confirm().disabled).toBe(true);
    await type("[data-testid=delete-board-name]", " Social ");
    expect(confirm().disabled).toBe(false);

    confirm().click();
    await flushPromises();
    expect(boardService.remove).toHaveBeenCalledWith("b1");
    expect(useWorkspaceStore().allBoards).toEqual([]);
    expect(push).toHaveBeenCalledWith("/boards/archived");
    wrapper.unmount();
  });

  it("sends one request when Enter and the button come together, and can't be closed meanwhile", async () => {
    let finish: () => void = () => {};
    vi.mocked(boardService.remove).mockReset().mockReturnValue(new Promise<void>((r) => (finish = r)));
    const wrapper = mountWith(["BoardView", "BoardArchive", "BoardDelete"], false, true);

    await wrapper.get("[data-testid=delete-board]").trigger("click");
    await flushPromises();
    await type("[data-testid=delete-board-name]", "Social");
    inBody("[data-testid=confirm-delete]")!.click();
    inBody("[data-testid=delete-board-name]")!.closest("form")!.dispatchEvent(new Event("submit"));
    document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
    await flushPromises();
    expect(boardService.remove).toHaveBeenCalledOnce();
    expect(inBody("[data-testid=confirm-delete]")).not.toBeNull();
    finish();
    await flushPromises();
    wrapper.unmount();
  });

  it("keeps the dialog open when it fails, so it can be tried again", async () => {
    vi.mocked(boardService.remove).mockRejectedValue(new Error("down"));
    push.mockClear();
    const wrapper = mountWith(["BoardView", "BoardArchive", "BoardDelete"], false, true);

    await wrapper.get("[data-testid=delete-board]").trigger("click");
    await flushPromises();
    await type("[data-testid=delete-board-name]", "Social");
    inBody("[data-testid=confirm-delete]")!.click();
    await flushPromises();
    expect(inBody("[data-testid=confirm-delete]")).not.toBeNull();
    expect(push).not.toHaveBeenCalled();
    wrapper.unmount();
  });
});

describe("BoardSettingsView activity (#287)", () => {
  it("opens the board's activity, for who may see it: not for a member, or on an archived board", () => {
    const admin = mountWith(["BoardView", "BoardManage"]);
    expect(admin.get("[data-testid=board-activity] a").attributes("href")).toBe("/b/SOC/activity");
    admin.unmount();

    for (const [permissions, archived] of [[["BoardView"], false], [["BoardView", "BoardArchive", "BoardDelete"], true]] as [BoardPermission[], boolean][]) {
      const other = mountWith(permissions, false, archived);
      expect(other.find("[data-testid=board-activity]").exists()).toBe(false);
      other.unmount();
    }
  });
});

describe("BoardSettingsView subtitle (#291)", () => {
  const field = "[data-testid=board-subtitle-input]";

  it("saves itself when you leave the field, and is only sent when it was changed here", async () => {
    vi.mocked(boardService.update).mockReset().mockImplementation(async (_id, { name = "Renamed meanwhile", subtitle = "Someone else's" }) => ({ ...board.value!, name, subtitle }));
    const wrapper = mountWith(["BoardView", "BoardManage"], true);
    await wrapper.get(field).trigger("blur");
    expect(boardService.update).not.toHaveBeenCalled();

    await wrapper.get(field).setValue("  The  plan ");
    await wrapper.get(field).trigger("blur");
    await flushPromises();
    expect(boardService.update).toHaveBeenLastCalledWith("b1", { subtitle: "The plan" });
    expect(wrapper.get<HTMLInputElement>("[data-testid=board-name-input]").element.value).toBe("Renamed meanwhile");
    expect(wrapper.get<HTMLInputElement>(field).element.value).toBe("The plan");

    // A rename leaves it out, and shows the one that is there now.
    await wrapper.get("[data-testid=board-name-input]").setValue("Social media");
    await wrapper.get("[data-testid=board-name-input]").trigger("blur");
    await flushPromises();
    expect(boardService.update).toHaveBeenLastCalledWith("b1", { name: "Social media" });
    expect(wrapper.get<HTMLInputElement>(field).element.value).toBe("Someone else's");
    wrapper.unmount();
  });

  it("follows what someone else changed, and keeps what you are typing", async () => {
    vi.mocked(boardService.update).mockReset().mockImplementation(async (_id, { name }) => ({ ...board.value!, name: name! }));
    const wrapper = mountWith(["BoardView", "BoardManage"], true);
    const value = (testid: string) => wrapper.get<HTMLInputElement>(`[data-testid=${testid}]`).element.value;
    await wrapper.get("[data-testid=board-name-input]").setValue("Social med");
    // Saving a column here brings the whole board, with what a colleague changed meanwhile.
    board.value = { ...board.value!, name: "Socials", subtitle: "New" };
    await flushPromises();
    expect([value("board-name-input"), value("board-subtitle-input")]).toEqual(["Social med", "New"]);
    await wrapper.get(field).trigger("blur");
    await flushPromises();
    expect(boardService.update).toHaveBeenLastCalledWith("b1", { name: "Social med" });

    board.value = { ...board.value!, name: "Team", subtitle: "Newer" };
    await flushPromises();
    await wrapper.get(field).trigger("blur");
    await flushPromises();
    expect(boardService.update).toHaveBeenCalledTimes(1); // nothing was typed: nothing to put back
    expect([value("board-name-input"), value("board-subtitle-input")]).toEqual(["Team", "Newer"]);
    wrapper.unmount();
  });

  it("keeps what you typed and says why when it isn't saved", async () => {
    vi.mocked(boardService.update).mockReset().mockRejectedValue({ isAxiosError: true, response: { status: 400, data: { code: "VALIDATION_FAILED", message: "Some fields are invalid.", errors: { subtitle: ["Use at most 500 characters."] } } } });
    const wrapper = mountWith(["BoardView", "BoardManage"], true);
    await wrapper.get(field).setValue("Too long");
    await wrapper.get(field).trigger("keydown", { key: "Enter" });
    await flushPromises();
    expect(wrapper.get("[data-testid=board-general]").text()).toContain("Use at most 500 characters.");
    expect(wrapper.get<HTMLInputElement>(field).element.value).toBe("Too long");
    wrapper.unmount();
  });
});

describe("BoardSettingsView prefix field", () => {
  it("is locked for a Board Admin, who is told only Workspace Admins can change it", () => {
    const wrapper = mountWith(["BoardView", "BoardManage", "BoardManageMembers"]);
    expect(wrapper.get("[data-testid=board-prefix-input]").attributes("disabled")).toBeDefined();
    expect(wrapper.get("[data-testid=prefix-admin-only]").text()).toContain("Only Workspace Admins");
    expect(wrapper.get("[data-testid=board-name-input]").attributes("disabled")).toBeUndefined();
  });

  it("is editable with BoardChangePrefix until the board is locked", () => {
    const open = mountWith(["BoardView", "BoardManage", "BoardChangePrefix"]);
    expect(open.get("[data-testid=board-prefix-input]").attributes("disabled")).toBeUndefined();
    expect(open.find("[data-testid=prefix-admin-only]").exists()).toBe(false);

    const locked = mountWith(["BoardView", "BoardManage", "BoardChangePrefix"], true);
    expect(locked.get("[data-testid=board-prefix-input]").attributes("disabled")).toBeDefined();
    expect(locked.find("[data-testid=prefix-locked]").exists()).toBe(true);
  });
});
