import { beforeEach, describe, expect, it, vi } from "vitest";
import { h } from "vue";
import { TooltipProvider } from "reka-ui";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { AxiosError, AxiosHeaders } from "axios";
import { createMemoryHistory, createRouter } from "vue-router";
import UsersView from "@/views/UsersView.vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { routes } from "@/router";
import { useAuthStore } from "@/stores/auth";
import { authService, type Me } from "@/services/auth";
import { userService, type WorkspaceUser } from "@/services/users";
import { inviteService, type OpenInvite } from "@/services/invites";
import { useWorkspaceStore } from "@/stores/workspace";
import InviteUserDialog from "@/components/settings/InviteUserDialog.vue";
import { Select } from "@/components/ui/select";

vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));
vi.mock("@/services/feedback", () => ({ feedbackCountQuery: { queryKey: ["feedback", "count"], queryFn: () => 0 } }));
vi.mock("@/services/users", () => ({
  userService: { list: vi.fn(), changeRole: vi.fn(), disable: vi.fn(), enable: vi.fn(), erase: vi.fn() },
}));
vi.mock("@/services/invites", () => ({ inviteService: { inviteToWorkspace: vi.fn(), list: vi.fn(), change: vi.fn(), resend: vi.fn(), withdraw: vi.fn() } }));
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
    id: "1", email: "ann@example.test", displayName: "Ann", workspaceRole: "Admin", workspacePermissions: permissions, workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true,
  });
  await useAuthStore().login("ann@example.test", "pw");
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push("/settings/users");
  const wrapper = mount({ render: () => h(TooltipProvider, () => h(UsersView)) }, { global: { plugins: [pinia, router] }, attachTo: document.body });
  await flushPromises();
  return wrapper;
}

/** Reka menus and dialogs render in a portal, outside the wrapper. */
const inBody = (selector: string) => document.querySelector<HTMLElement>(selector);

describe("UsersView", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(userService.list).mockResolvedValue([admin, member]);
    vi.mocked(inviteService.list).mockResolvedValue([]);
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

    expect(userService.disable).toHaveBeenCalledWith("2", false);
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

  describe("erasing personal data (#240)", () => {
    const refused = (status: number, code: string, message: string) =>
      new AxiosError("refused", undefined, undefined, undefined, { status, statusText: "", headers: {}, config: { headers: new AxiosHeaders() }, data: { code, message } });
    const openMenu = async (wrapper: Awaited<ReturnType<typeof mountAs>>) => {
      await wrapper.get("[data-testid='user-row-bob@example.test'] [data-testid=user-actions]").trigger("keydown", { key: "Enter" });
      await flushPromises();
    };
    const type = async (name: string) => {
      const input = inBody("[data-testid=erase-user-name]") as HTMLInputElement;
      input.value = name;
      input.dispatchEvent(new Event("input"));
      await flushPromises();
    };
    const button = () => inBody("[data-testid=confirm-erase]") as HTMLButtonElement;

    it("is only offered for someone who is disabled", async () => {
      const wrapper = await mountAs(["WorkspaceManageUsers"]);
      await openMenu(wrapper);
      expect(inBody("[data-testid=disable-user]")).not.toBeNull();
      expect(inBody("[data-testid=erase-user]")).toBeNull();
      wrapper.unmount();
    });

    it("needs their name typed, and then they are gone from the list", async () => {
      vi.mocked(userService.list).mockResolvedValue([admin, { ...member, displayName: "Bob  de Boer", isDisabled: true }]);
      vi.mocked(userService.erase).mockResolvedValue();
      const wrapper = await mountAs(["WorkspaceManageUsers"]);
      await openMenu(wrapper);
      inBody("[data-testid=erase-user]")!.click();
      await flushPromises();

      expect(button().disabled).toBe(true);
      await type("Bob");
      expect(button().disabled).toBe(true);
      await type(" Bob de Boer "); // the page shows the two spaces as one
      expect(button().disabled).toBe(false);
      button().click();
      await flushPromises();

      expect(userService.erase).toHaveBeenCalledExactlyOnceWith("2");
      expect(inBody("[data-testid=erase-dialog]")).toBeNull();
      expect(wrapper.find("[data-testid='user-row-bob@example.test']").exists()).toBe(false);
      expect(success).toHaveBeenCalledWith("Personal data erased");
      wrapper.unmount();
    });

    it("stays open with the reason when it is refused, and reads the list again when that is out of date", async () => {
      vi.mocked(userService.list).mockResolvedValue([admin, { ...member, isDisabled: true }]);
      vi.mocked(userService.erase).mockRejectedValue(refused(409, "USER_NOT_DISABLED", "Disable them first."));
      const wrapper = await mountAs(["WorkspaceManageUsers"]);
      await openMenu(wrapper);
      inBody("[data-testid=erase-user]")!.click();
      await flushPromises();
      await type("Bob");
      button().click();
      await flushPromises();

      expect(inBody("[data-testid=erase-dialog] [role=alert]")!.textContent).toBe("Disable them first.");
      expect(userService.list).toHaveBeenCalledTimes(2);
      expect(success).not.toHaveBeenCalled();
      wrapper.unmount();
    });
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

  describe("open invitations (#199)", () => {
    const day = 86_400_000;
    const invite = (email: string, days: number, extra: Partial<OpenInvite> = {}): OpenInvite => ({
      id: email, email, workspaceRole: "Member", boards: [], invitedById: "1", invitedBy: "Ann", invitedAt: new Date(Date.now() - day).toISOString(),
      expiresAt: new Date(Date.now() + days * day).toISOString(), version: "v1", ...extra,
    });
    const choose = async (wrapper: Awaited<ReturnType<typeof mountAs>>, email: string, action: string) => {
      await wrapper.get(`[data-testid='invite-row-${email}'] [data-testid=invite-actions]`).trigger("keydown", { key: "Enter" });
      await flushPromises();
      inBody(`[data-testid=${action}]`)!.click();
      await flushPromises();
    };

    it("shows nothing without any, and a row for each with what it gives", async () => {
      const none = await mountAs(["WorkspaceManageUsers"]);
      expect(none.find("[data-testid=open-invites]").exists()).toBe(false);
      none.unmount();

      vi.mocked(inviteService.list).mockResolvedValue([
        invite("old@x.test", -1),
        invite("new@x.test", 5, { boards: [{ boardId: "b", name: "Social", role: "Admin" }] }),
        invite("boss@x.test", 7, { workspaceRole: "Admin" }),
      ]);
      const wrapper = await mountAs(["WorkspaceManageUsers"]);
      const row = (email: string) => wrapper.get(`[data-testid='invite-row-${email}']`).text();
      expect(row("old@x.test")).toContain("Expired");
      expect(row("old@x.test")).toContain("No boards");
      expect(row("new@x.test")).toContain("5 days left");
      expect(row("new@x.test")).toMatch(/Social\s*admin/);
      expect(row("boss@x.test")).toContain("Workspace Admin");
      wrapper.unmount();
    });

    describe("of someone who is being disabled (#233)", () => {
      const byBob = { invitedById: "2", invitedBy: "Bob" };
      const askToDisable = async (wrapper: Awaited<ReturnType<typeof mountAs>>) => {
        await wrapper.get("[data-testid='user-row-bob@example.test'] [data-testid=user-actions]").trigger("keydown", { key: "Enter" });
        await flushPromises();
        inBody("[data-testid=disable-user]")!.click();
        await flushPromises();
      };
      const confirm = async () => {
        inBody("[data-testid=confirm-disable]")!.click();
        await flushPromises();
      };
      beforeEach(() => void vi.mocked(userService.disable).mockResolvedValue({ ...member, isDisabled: true }));

      it("lists the ones they sent that still work, and leaves them unless asked", async () => {
        vi.mocked(inviteService.list).mockResolvedValue([
          invite("old@x.test", -1, byBob),
          invite("new@x.test", 5, { ...byBob, boards: [{ boardId: "b", name: "Social", role: "Admin" }, { boardId: "c", name: "Web", role: "Member" }] }),
          invite("boss@x.test", 5, { ...byBob, workspaceRole: "Admin" }),
          invite("same-name@x.test", 5, { invitedById: "3", invitedBy: "Bob" }), // another Bob
        ]);
        const wrapper = await mountAs(["WorkspaceManageUsers"]);
        await askToDisable(wrapper);

        const items = [...inBody("[data-testid=sent-invites]")!.querySelectorAll("li")].map((li) => [...li.children].map((c) => c.textContent));
        expect(items).toEqual([["new@x.test", "Social (admin), Web"], ["boss@x.test", "Workspace Admin"]]);
        expect(inBody("[role=alertdialog]")!.textContent).toMatch(/2 invitations they sent still work,\s+also after you disable them/);
        expect(inBody("[data-testid=withdraw-invites]")!.getAttribute("aria-checked")).toBe("false");

        await confirm();
        expect(userService.disable).toHaveBeenCalledWith("2", false);
        expect(success).toHaveBeenCalledWith("Bob is disabled");
        wrapper.unmount();
      });

      it("withdraws them when that is chosen, and shows the list without them", async () => {
        vi.mocked(inviteService.list).mockResolvedValue([invite("new@x.test", 5, byBob), invite("anns@x.test", 5)]);
        const wrapper = await mountAs(["WorkspaceManageUsers"]);
        await askToDisable(wrapper);
        inBody("[data-testid=withdraw-invites]")!.click();
        await flushPromises();
        vi.mocked(inviteService.list).mockResolvedValue([invite("anns@x.test", 5)]);
        await confirm();

        expect(userService.disable).toHaveBeenCalledWith("2", true);
        expect(success).toHaveBeenCalledWith("Bob is disabled, and the invitations they sent are withdrawn");
        expect(wrapper.find("[data-testid='invite-row-new@x.test']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='invite-row-anns@x.test']").exists()).toBe(true);
        wrapper.unmount();
      });

      it("names the checkbox after how many there are, also when more come in while it is open", async () => {
        vi.mocked(inviteService.list).mockResolvedValue([invite("new@x.test", 5, byBob)]);
        const wrapper = await mountAs(["WorkspaceManageUsers"]);
        let answer!: (v: OpenInvite[]) => void;
        vi.mocked(inviteService.list).mockReturnValue(new Promise((resolve) => (answer = resolve)));
        await askToDisable(wrapper);
        const name = () => inBody("[data-testid=withdraw-invites]")!.getAttribute("aria-label");
        expect(name()).toBe("Withdraw this invitation too");
        answer([invite("new@x.test", 5, byBob), invite("two@x.test", 5, byBob)]);
        await flushPromises();
        expect(name()).toBe("Withdraw these invitations too");
        wrapper.unmount();
      });

      it("starts unticked every time", async () => {
        vi.mocked(inviteService.list).mockResolvedValue([invite("new@x.test", 5, byBob)]);
        const wrapper = await mountAs(["WorkspaceManageUsers"]);
        await askToDisable(wrapper);
        inBody("[data-testid=withdraw-invites]")!.click();
        await flushPromises();
        [...document.querySelectorAll<HTMLElement>("[role=alertdialog] button")].find((b) => b.textContent!.trim() === "Cancel")!.click();
        await flushPromises();
        expect(userService.disable).not.toHaveBeenCalled();

        await askToDisable(wrapper);
        expect(inBody("[data-testid=withdraw-invites]")!.getAttribute("aria-checked")).toBe("false");
        wrapper.unmount();
      });

      it("waits for the answer before it lets you disable, and only the newest answer counts", async () => {
        const answers: { resolve: (v: OpenInvite[]) => void; reject: (e: Error) => void }[] = [];
        vi.mocked(inviteService.list).mockImplementation(() => new Promise((resolve, reject) => answers.push({ resolve, reject })));
        const wrapper = await mountAs(["WorkspaceManageUsers"]);
        await askToDisable(wrapper);
        expect(inBody("[data-testid=sent-invites-loading]")).not.toBeNull();
        await confirm();
        expect(userService.disable).not.toHaveBeenCalled();

        answers[1]!.resolve([invite("new@x.test", 5, byBob)]);
        await flushPromises();
        answers[0]!.reject(new Error("down")); // the page's own first question, answered last
        await flushPromises();
        expect(inBody("[data-testid=sent-invites]")!.textContent).toContain("new@x.test");
        expect(inBody("[data-testid=sent-invites-unknown]")).toBeNull();
        await confirm();
        expect(userService.disable).toHaveBeenCalledWith("2", false);
        wrapper.unmount();
      });

      it("takes the withdrawn ones out of the list, also when reading it again fails", async () => {
        vi.mocked(inviteService.list).mockResolvedValue([invite("old@x.test", -1, byBob), invite("new@x.test", 5, byBob)]);
        const wrapper = await mountAs(["WorkspaceManageUsers"]);
        await askToDisable(wrapper);
        inBody("[data-testid=withdraw-invites]")!.click();
        await flushPromises();
        vi.mocked(inviteService.list).mockRejectedValue(new Error("down"));
        await confirm();
        expect(wrapper.find("[data-testid='invite-row-new@x.test']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='invite-row-old@x.test']").exists()).toBe(true); // expired: not withdrawn
        wrapper.unmount();
      });

      it("reads them again when it asks, and says so when that isn't possible", async () => {
        const wrapper = await mountAs(["WorkspaceManageUsers"]);
        vi.mocked(inviteService.list).mockResolvedValue([invite("just-now@x.test", 7, byBob)]);
        await askToDisable(wrapper);
        expect(inBody("[data-testid=sent-invites]")!.textContent).toContain("just-now@x.test");
        wrapper.unmount();

        vi.mocked(inviteService.list).mockRejectedValue(new Error("down"));
        const offline = await mountAs(["WorkspaceManageUsers"]);
        await askToDisable(offline);
        expect(inBody("[data-testid=sent-invites]")).toBeNull();
        expect(inBody("[data-testid=sent-invites-unknown]")!.textContent).toContain("keep working");
        await confirm();
        expect(userService.disable).toHaveBeenCalledWith("2", false);
        offline.unmount();
      });
    });

    it("sends again, and withdraws only after confirming", async () => {
      vi.mocked(inviteService.list).mockResolvedValue([invite("old@x.test", -1)]);
      vi.mocked(inviteService.resend).mockResolvedValue(invite("old@x.test", 7));
      vi.mocked(inviteService.withdraw).mockResolvedValue();
      const wrapper = await mountAs(["WorkspaceManageUsers"]);

      await choose(wrapper, "old@x.test", "invite-resend");
      expect(wrapper.get("[data-testid=invite-time]").text()).toBe("7 days left");

      await choose(wrapper, "old@x.test", "invite-withdraw");
      expect(inviteService.withdraw).not.toHaveBeenCalled();
      inBody("[data-testid=confirm-withdraw]")!.click();
      await flushPromises();
      expect(inviteService.withdraw).toHaveBeenCalledWith("old@x.test");
      expect(wrapper.find("[data-testid=open-invites]").exists()).toBe(false);
      wrapper.unmount();
    });

    it("changes the role and boards in the filled-in dialog", async () => {
      const open = invite("new@x.test", 5, { boards: [{ boardId: "m", name: "MKT", role: "Admin" }, { boardId: "o", name: "OLD", role: "Member" }] });
      vi.mocked(inviteService.list).mockResolvedValue([open]);
      vi.mocked(inviteService.change).mockResolvedValue(open);
      const wrapper = await mountAs(["WorkspaceManageUsers"]);
      const board = (id: string, prefix: string, isArchived = false) => ({ id, name: prefix, prefix, isArchived });
      useWorkspaceStore().allBoards = [board("m", "MKT"), board("w", "WEB"), board("o", "OLD", true)];

      await choose(wrapper, "new@x.test", "invite-change");
      const email = inBody("[data-testid=invite-email]") as HTMLInputElement;
      expect([email.value, email.disabled]).toEqual(["new@x.test", true]);
      inBody("[data-testid=invite-board-WEB]")!.click();
      await flushPromises();
      inBody("[data-testid=invite-submit]")!.click();
      await flushPromises();
      // The archived board it already had stays on it.
      expect(vi.mocked(inviteService.change).mock.lastCall).toEqual([open, "Member", expect.arrayContaining([
        { boardId: "m", role: "Admin" }, { boardId: "o", role: "Member" }, { boardId: "w", role: "Member" },
      ])]);
      expect(success).toHaveBeenCalledWith("Invitation for new@x.test changed");
      wrapper.unmount();
    });

    it("offers to change the invitation someone already has", async () => {
      vi.mocked(inviteService.list).mockResolvedValue([invite("new@x.test", 5)]);
      vi.mocked(inviteService.inviteToWorkspace).mockRejectedValue(new AxiosError("x", "E", undefined, undefined, {
        status: 409, statusText: "", headers: {}, config: { headers: new AxiosHeaders() }, data: { code: "ALREADY_INVITED", message: "This person is already invited." },
      }));
      const wrapper = await mountAs(["WorkspaceManageUsers"]);
      await wrapper.get("[data-testid=invite-user]").trigger("click");
      await flushPromises();
      const input = inBody("[data-testid=invite-email]") as HTMLInputElement;
      input.value = "NEW@x.test";
      input.dispatchEvent(new Event("input"));
      await flushPromises();
      inBody("[data-testid=invite-submit]")!.click();
      await flushPromises();
      expect(inBody("[data-testid=invite-existing]")!.textContent).toContain("Already invited: 5 days left");
      inBody("[data-testid=invite-change-existing]")!.click();
      await flushPromises();
      expect(inBody("[role=dialog]")!.textContent).toContain("Change invitation");
      expect((inBody("[data-testid=invite-email]") as HTMLInputElement).value).toBe("new@x.test");
      wrapper.unmount();
    });
  });
});
