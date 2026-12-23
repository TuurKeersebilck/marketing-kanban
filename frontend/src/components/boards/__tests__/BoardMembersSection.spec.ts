import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import BoardMembersSection from "@/components/boards/BoardMembersSection.vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { useAuthStore } from "@/stores/auth";
import { authService } from "@/services/auth";
import { boardMemberService, type BoardMember } from "@/services/boards";
import { inviteService } from "@/services/invites";

vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));
vi.mock("@/services/boards", () => ({ boardMemberService: { list: vi.fn(), changeRole: vi.fn(), remove: vi.fn() } }));
vi.mock("@/services/invites", () => ({ inviteService: { inviteToBoard: vi.fn(), listForBoard: vi.fn(), withdrawFromBoard: vi.fn() } }));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const ann: BoardMember = { userId: "1", displayName: "Ann", email: "ann@example.test", role: "Admin", isDisabled: false, addedAt: "", avatarUrl: null };
const bob: BoardMember = { userId: "2", displayName: "Bob", email: "bob@example.test", role: "Member", isDisabled: false, addedAt: "", avatarUrl: "/api/users/2/avatar?v=3" };

async function mountSection() {
  const pinia = createPinia();
  setActivePinia(pinia);
  vi.mocked(authService.login).mockResolvedValue({
    id: "1", email: "ann@example.test", displayName: "Ann", workspaceRole: "Member", workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true,
  });
  await useAuthStore().login("ann@example.test", "pw");
  const wrapper = mount(BoardMembersSection, {
    props: { boardId: "b1", boardName: "Social" },
    global: { plugins: [pinia] },
    attachTo: document.body,
  });
  await flushPromises();
  return wrapper;
}

const inBody = (selector: string) => document.querySelector<HTMLElement>(selector);

describe("BoardMembersSection", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(boardMemberService.list).mockResolvedValue([ann, bob]);
    vi.mocked(inviteService.listForBoard).mockResolvedValue([]);
  });

  it("shows each member's profile picture, or initials without one", async () => {
    vi.mocked(boardMemberService.list).mockResolvedValue([ann, bob]);
    const wrapper = await mountSection();
    expect(wrapper.findAllComponents(UserAvatar).map((a) => [a.props("name"), a.props("url")])).toEqual([
      ["Ann", null],
      ["Bob", "/api/users/2/avatar?v=3"],
    ]);
    wrapper.unmount();
  });

  it("lists the members and marks yourself", async () => {
    const wrapper = await mountSection();
    expect(boardMemberService.list).toHaveBeenCalledWith("b1");
    expect(wrapper.get("[data-testid='member-row-ann@example.test']").text()).toContain("You");
    expect(wrapper.get("[data-testid='member-row-bob@example.test']").text()).toContain("Member");
    wrapper.unmount();
  });

  it("removes someone only after confirming", async () => {
    vi.mocked(boardMemberService.remove).mockResolvedValue();
    const wrapper = await mountSection();

    await wrapper.get("[data-testid='member-row-bob@example.test'] [data-testid=remove-member]").trigger("click");
    await flushPromises();
    expect(boardMemberService.remove).not.toHaveBeenCalled();
    inBody("[data-testid=confirm-remove-member]")!.click();
    await flushPromises();

    expect(boardMemberService.remove).toHaveBeenCalledWith("b1", "2");
    expect(wrapper.find("[data-testid='member-row-bob@example.test']").exists()).toBe(false);
    expect(wrapper.emitted("selfChanged")).toBeUndefined();
    wrapper.unmount();
  });

  it("tells the page when you leave the board yourself", async () => {
    vi.mocked(boardMemberService.remove).mockResolvedValue();
    const wrapper = await mountSection();

    await wrapper.get("[data-testid='member-row-ann@example.test'] [data-testid=remove-member]").trigger("click");
    await flushPromises();
    inBody("[data-testid=confirm-remove-member]")!.click();
    await flushPromises();

    expect(wrapper.emitted("selfChanged")).toHaveLength(1);
    wrapper.unmount();
  });

  it("keeps the row when the server refuses (last Board Admin)", async () => {
    vi.mocked(boardMemberService.remove).mockRejectedValue({
      isAxiosError: true,
      response: { status: 409, data: { code: "LAST_BOARD_ADMIN", message: "A board needs at least one Board Admin." } },
    });
    const wrapper = await mountSection();

    await wrapper.get("[data-testid='member-row-ann@example.test'] [data-testid=remove-member]").trigger("click");
    await flushPromises();
    inBody("[data-testid=confirm-remove-member]")!.click();
    await flushPromises();

    expect(error).toHaveBeenCalled();
    expect(wrapper.find("[data-testid='member-row-ann@example.test']").exists()).toBe(true);
    expect(wrapper.emitted("selfChanged")).toBeUndefined();
    wrapper.unmount();
  });

  it("adds an existing account and reloads the list", async () => {
    vi.mocked(inviteService.inviteToBoard).mockResolvedValue({ outcome: "AddedToBoard", email: "cleo@example.test" });
    const wrapper = await mountSection();
    vi.mocked(boardMemberService.list).mockResolvedValue([ann, bob, { ...bob, userId: "3", displayName: "Cleo", email: "cleo@example.test" }]);

    await wrapper.get("[data-testid=add-member]").trigger("click");
    await flushPromises();
    const email = inBody("[data-testid=add-member-email]") as HTMLInputElement;
    email.value = "cleo@example.test";
    email.dispatchEvent(new Event("input"));
    await flushPromises();
    inBody("[data-testid=add-member-submit]")!.click();
    await flushPromises();

    expect(inviteService.inviteToBoard).toHaveBeenCalledWith("b1", "cleo@example.test", "Member");
    expect(success).toHaveBeenCalledWith("cleo@example.test was added to Social");
    expect(wrapper.find("[data-testid='member-row-cleo@example.test']").exists()).toBe(true);
    wrapper.unmount();
  });

  it("shows who is invited to this board and takes them off after confirming (#199)", async () => {
    vi.mocked(inviteService.listForBoard).mockResolvedValue([
      { id: "i1", email: "new@x.test", role: "Member", expiresAt: new Date(Date.now() + 3 * 86_400_000).toISOString() },
    ]);
    vi.mocked(inviteService.withdrawFromBoard).mockResolvedValue();
    const wrapper = await mountSection();
    const row = wrapper.get("[data-testid='board-invite-new@x.test']");
    expect(row.text()).toContain("3 days left");
    await row.get("[data-testid=withdraw-board-invite]").trigger("click");
    await flushPromises();
    expect(inviteService.withdrawFromBoard).not.toHaveBeenCalled();
    inBody("[data-testid=confirm-withdraw-board-invite]")!.click();
    await flushPromises();
    expect(inviteService.withdrawFromBoard).toHaveBeenCalledWith("b1", "i1");
    expect(wrapper.find("[data-testid=board-invites]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("still shows the members when the invitations can't be loaded", async () => {
    vi.mocked(inviteService.listForBoard).mockRejectedValue(new Error("down"));
    const wrapper = await mountSection();
    expect(wrapper.text()).toContain("bob@example.test");
    expect(wrapper.find("[data-testid=board-invites]").exists()).toBe(false);
    wrapper.unmount();
  });
});
