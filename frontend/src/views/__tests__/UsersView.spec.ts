import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import UsersView from "@/views/UsersView.vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { routes } from "@/router";
import { useAuthStore } from "@/stores/auth";
import { authService, type Me } from "@/services/auth";
import { userService, type WorkspaceUser } from "@/services/users";
import { inviteService } from "@/services/invites";
import { useWorkspaceStore } from "@/stores/workspace";
import InviteUserDialog from "@/components/settings/InviteUserDialog.vue";
import { Select } from "@/components/ui/select";

vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));
vi.mock("@/services/users", () => ({
  userService: { list: vi.fn(), changeRole: vi.fn(), disable: vi.fn(), enable: vi.fn() },
}));
vi.mock("@/services/invites", () => ({ inviteService: { inviteToWorkspace: vi.fn() } }));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const admin: WorkspaceUser = {
  id: "1", displayName: "Ann", email: "ann@example.test", workspaceRole: "Admin", isDisabled: false, boards: [], createdAt: "", avatarUrl: null,
};
const member: WorkspaceUser = {
  id: "2", displayName: "Bob", email: "bob@example.test", workspaceRole: "Member", isDisabled: false,
  boards: [{ id: "b", name: "Social", role: "Admin" }], createdAt: "", avatarUrl: "/api/users/2/avatar?v=3",
};

async function mountAs(permissions: Me["workspacePermissions"]) {
  const pinia = createPinia();
  setActivePinia(pinia);
  vi.mocked(authService.login).mockResolvedValue({
    id: "1", email: "ann@example.test", displayName: "Ann", workspaceRole: "Admin", workspacePermissions: permissions, workspaceTimeZone: "Europe/Brussels", avatarUrl: null,
  });
  await useAuthStore().login("ann@example.test", "pw");
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push("/settings/users");
  const wrapper = mount(UsersView, { global: { plugins: [pinia, router] }, attachTo: document.body });
  await flushPromises();
  return wrapper;
}

/** Reka menus and dialogs render in a portal, outside the wrapper. */
const inBody = (selector: string) => document.querySelector<HTMLElement>(selector);

describe("UsersView", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(userService.list).mockResolvedValue([admin, member]);
  });

  it("asks nothing from the server without the permission", async () => {
    const wrapper = await mountAs([]);
    expect(userService.list).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("No access");
    wrapper.unmount();
  });

  it("shows each person's profile picture, or initials without one", async () => {
    const wrapper = await mountAs(["WorkspaceManageUsers"]);
    expect(wrapper.findAllComponents(UserAvatar).map((a) => [a.props("name"), a.props("url")])).toEqual([
      ["Ann", null],
      ["Bob", "/api/users/2/avatar?v=3"],
    ]);
    wrapper.unmount();
  });

  it("lists people with their boards, and marks yourself", async () => {
    const wrapper = await mountAs(["WorkspaceManageUsers"]);

    const self = wrapper.get("[data-testid='user-row-ann@example.test']");
    expect(self.text()).toContain("You");
    expect(self.text()).toContain("All boards");
    expect(self.find("[data-testid=user-actions]").exists()).toBe(false); // can't disable yourself
    expect(wrapper.get("[data-testid='user-row-bob@example.test']").text()).toContain("Social (admin)");
    wrapper.unmount();
  });

  it("disables someone only after confirming", async () => {
    vi.mocked(userService.disable).mockResolvedValue({ ...member, isDisabled: true });
    const wrapper = await mountAs(["WorkspaceManageUsers"]);

    await wrapper.get("[data-testid='user-row-bob@example.test'] [data-testid=user-actions]").trigger("keydown", { key: "Enter" });
    await flushPromises();
    inBody("[data-testid=disable-user]")!.click();
    await flushPromises();
    expect(userService.disable).not.toHaveBeenCalled();

    inBody("[data-testid=confirm-disable]")!.click();
    await flushPromises();

    expect(userService.disable).toHaveBeenCalledWith("2");
    expect(wrapper.find("[data-testid='user-row-bob@example.test'] [data-testid=disabled-badge]").exists()).toBe(true);
    expect(success).toHaveBeenCalledWith("Bob is disabled");
    wrapper.unmount();
  });

  it("shows the server's refusal, such as the last-admin guard, as a toast", async () => {
    vi.mocked(userService.enable).mockRejectedValue(new Error("boom"));
    vi.mocked(userService.list).mockResolvedValue([admin, { ...member, isDisabled: true }]);
    const wrapper = await mountAs(["WorkspaceManageUsers"]);

    await wrapper.get("[data-testid='user-row-bob@example.test'] [data-testid=user-actions]").trigger("keydown", { key: "Enter" });
    await flushPromises();
    inBody("[data-testid=enable-user]")!.click();
    await flushPromises();

    expect(error).toHaveBeenCalled();
    expect(wrapper.find("[data-testid='user-row-bob@example.test'] [data-testid=disabled-badge]").exists()).toBe(true);
    wrapper.unmount();
  });

  it("invites by email from the dialog", async () => {
    vi.mocked(inviteService.inviteToWorkspace).mockResolvedValue({ outcome: "Invited", email: "new@example.test" });
    const wrapper = await mountAs(["WorkspaceManageUsers"]);

    await wrapper.get("[data-testid=invite-user]").trigger("click");
    await flushPromises();
    const input = inBody("[data-testid=invite-email]") as HTMLInputElement;
    input.value = "not-an-email";
    input.dispatchEvent(new Event("input"));
    await flushPromises(); // the Input's v-model emits on the next tick
    inBody("[data-testid=invite-submit]")!.click();
    await flushPromises();
    expect(inviteService.inviteToWorkspace).not.toHaveBeenCalled();

    input.value = " new@example.test ";
    input.dispatchEvent(new Event("input"));
    await flushPromises(); // the Input's v-model emits on the next tick
    inBody("[data-testid=invite-submit]")!.click();
    await flushPromises();

    expect(inviteService.inviteToWorkspace).toHaveBeenCalledWith("new@example.test", "Member", []);
    expect(success).toHaveBeenCalledWith("Invitation sent to new@example.test");
    wrapper.unmount();
  });

  it("sends the chosen boards with their roles, and none for an admin (#190)", async () => {
    vi.mocked(inviteService.inviteToWorkspace).mockResolvedValue({ outcome: "Invited", email: "new@example.test" });
    const wrapper = await mountAs(["WorkspaceManageUsers"]);
    const board = (id: string, prefix: string, isArchived = false) => ({ id, name: prefix, prefix, isArchived });
    useWorkspaceStore().allBoards = [board("m", "MKT"), board("w", "WEB"), board("o", "OLD", true)];
    const invite = async (before: () => Promise<void> | void) => {
      await wrapper.get("[data-testid=invite-user]").trigger("click");
      await flushPromises();
      const input = inBody("[data-testid=invite-email]") as HTMLInputElement;
      input.value = "new@example.test";
      input.dispatchEvent(new Event("input"));
      await before();
      await flushPromises();
      inBody("[data-testid=invite-submit]")!.click();
      await flushPromises();
      return vi.mocked(inviteService.inviteToWorkspace).mock.lastCall;
    };

    expect(await invite(() => {
      expect(inBody("[data-testid=invite-board-OLD]")).toBeNull();
      inBody("[data-testid=invite-board-WEB]")!.click();
      inBody("[data-testid=invite-board-MKT]")!.click();
      inBody("[data-testid=invite-board-MKT]")!.click(); // changed their mind
    })).toEqual(["new@example.test", "Member", [{ boardId: "w", role: "Member" }]]);

    expect(await invite(async () => {
      expect((inBody("[data-testid=invite-board-WEB]") as HTMLInputElement).checked).toBe(false); // starts empty again
      inBody("[data-testid=invite-board-WEB]")!.click();
      wrapper.getComponent(InviteUserDialog).findAllComponents(Select)[0]!.vm.$emit("update:modelValue", "Admin");
      await flushPromises();
      expect(inBody("[data-testid=invite-boards]")).toBeNull();
      expect(inBody("[data-testid=invite-admin-note]")!.textContent).toContain("every board");
    })).toEqual(["new@example.test", "Admin", []]);
    wrapper.unmount();
  });
});
