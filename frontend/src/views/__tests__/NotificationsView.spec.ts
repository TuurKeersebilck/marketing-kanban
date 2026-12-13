import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, RouterLinkStub } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import NotificationsView from "@/views/NotificationsView.vue";
import { useAuthStore } from "@/stores/auth";
import type { Me } from "@/services/auth";
import { notificationService, type NotificationPreference } from "@/services/notifications";

vi.mock("@/services/notifications", async (orig) => ({
  ...(await orig<typeof import("@/services/notifications")>()),
  notificationService: { defaults: vi.fn(), setDefault: vi.fn(), mine: vi.fn(), setMine: vi.fn() },
}));
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success: vi.fn(), error }) }));

const prefs = (over: Partial<Record<string, Partial<NotificationPreference>>> = {}): NotificationPreference[] =>
  (["Assigned", "StatusChanged", "DueDateChanged", "Commented"] as const).map((event) => ({
    event, enabled: null, default: true, ...over[event],
  }));

type Vm = { setMine: (e: string, v: unknown) => Promise<void>; setDefault: (e: string, v: unknown) => Promise<void> };

async function mountAs(permissions: Me["workspacePermissions"]) {
  setActivePinia(createPinia());
  useAuthStore().user = {
    id: "1", email: "a@example.test", displayName: "A", workspaceRole: "Member", workspacePermissions: permissions,
    workspaceTimeZone: "Europe/Brussels", avatarUrl: null,
  };
  const wrapper = mount(NotificationsView, { global: { stubs: { RouterLink: RouterLinkStub } } });
  await flushPromises();
  return wrapper;
}
const text = (wrapper: ReturnType<typeof mount>, testid: string) => wrapper.find(`[data-testid=${testid}]`).text();

describe("NotificationsView", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(notificationService.mine).mockResolvedValue(prefs({ StatusChanged: { enabled: false } }));
    vi.mocked(notificationService.defaults).mockResolvedValue([
      { event: "Assigned", enabled: true }, { event: "StatusChanged", enabled: true },
      { event: "DueDateChanged", enabled: false }, { event: "Commented", enabled: true },
    ]);
  });

  it("shows each choice, with the default it falls back to; no defaults section for members", async () => {
    vi.mocked(notificationService.mine).mockResolvedValue(prefs({ StatusChanged: { enabled: false }, DueDateChanged: { default: false } }));
    const wrapper = await mountAs([]);

    expect(text(wrapper, "mine-Assigned")).toContain("Default (On)");
    expect(text(wrapper, "mine-StatusChanged")).toContain("Off");
    expect(text(wrapper, "mine-DueDateChanged")).toContain("Default (Off)");
    expect(wrapper.find("[data-testid=notification-defaults]").exists()).toBe(false);
    expect(notificationService.defaults).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it("groups the reminders, where reminders for watched tickets are off by default", async () => {
    vi.mocked(notificationService.mine).mockResolvedValue([
      ...prefs(),
      { event: "DueTomorrow", enabled: null, default: true },
      { event: "DueToday", enabled: null, default: true },
      { event: "Overdue", enabled: false, default: true },
      { event: "RemindersForWatched", enabled: null, default: false },
    ]);
    const wrapper = await mountAs([]);

    expect(wrapper.text()).toContain("Due-date reminders");
    expect(text(wrapper, "mine-DueTomorrow")).toContain("Default (On)");
    expect(text(wrapper, "mine-Overdue")).toContain("Off");
    expect(text(wrapper, "mine-RemindersForWatched")).toContain("Default (Off)");
    wrapper.unmount();
  });

  it("saves a choice at once, and Default sends null", async () => {
    vi.mocked(notificationService.setMine).mockResolvedValue(prefs({ Commented: { enabled: false } }));
    const wrapper = await mountAs([]);
    const vm = wrapper.vm as unknown as Vm;

    await vm.setMine("Commented", "off");
    await vm.setMine("StatusChanged", "default");
    await flushPromises();

    expect(notificationService.setMine).toHaveBeenCalledWith("Commented", false);
    expect(notificationService.setMine).toHaveBeenCalledWith("StatusChanged", null);
    expect(text(wrapper, "mine-Commented")).toContain("Off");
    // Each answer only updates its own row.
    expect(text(wrapper, "mine-StatusChanged")).toContain("Default");
    wrapper.unmount();
  });

  it("keeps a change to another row made while a save runs", async () => {
    let finish!: (v: NotificationPreference[]) => void;
    vi.mocked(notificationService.setMine)
      .mockImplementationOnce(() => new Promise((r) => (finish = r)))
      .mockResolvedValueOnce(prefs({ Assigned: { enabled: false } }));
    const wrapper = await mountAs([]);
    const vm = wrapper.vm as unknown as Vm;

    void vm.setMine("Commented", "off");
    await vm.setMine("Assigned", "off");
    finish(prefs({ Commented: { enabled: false } })); // its Assigned is still null
    await flushPromises();

    expect(text(wrapper, "mine-Assigned")).toContain("Off");
    expect(text(wrapper, "mine-Commented")).toContain("Off");
    wrapper.unmount();
  });

  it("puts a choice back when saving fails", async () => {
    vi.mocked(notificationService.setMine).mockRejectedValue({ isAxiosError: true, response: { status: 500, data: { code: "X", message: "Boom" } } });
    const wrapper = await mountAs([]);

    await (wrapper.vm as unknown as Vm).setMine("Assigned", "off");
    await flushPromises();

    expect(error).toHaveBeenCalledWith("Boom");
    expect(text(wrapper, "mine-Assigned")).toContain("Default (On)");
    wrapper.unmount();
  });

  it("lets admins set the defaults, and their own Default option follows", async () => {
    vi.mocked(notificationService.setDefault).mockResolvedValue([
      { event: "Assigned", enabled: false }, { event: "StatusChanged", enabled: true },
      { event: "DueDateChanged", enabled: false }, { event: "Commented", enabled: true },
    ]);
    const wrapper = await mountAs(["WorkspaceManageSettings"]);
    expect(text(wrapper, "default-DueDateChanged")).toContain("Off");

    await (wrapper.vm as unknown as Vm).setDefault("Assigned", "off");
    await flushPromises();

    expect(notificationService.setDefault).toHaveBeenCalledWith("Assigned", false);
    expect(text(wrapper, "default-Assigned")).toContain("Off");
    expect(text(wrapper, "mine-Assigned")).toContain("Default (Off)");
    wrapper.unmount();
  });

  it("takes other defaults another admin changed meanwhile from the answer", async () => {
    vi.mocked(notificationService.setDefault).mockResolvedValue([
      { event: "Assigned", enabled: false }, { event: "StatusChanged", enabled: true },
      { event: "DueDateChanged", enabled: false }, { event: "Commented", enabled: false },
    ]);
    const wrapper = await mountAs(["WorkspaceManageSettings"]);

    await (wrapper.vm as unknown as Vm).setDefault("Assigned", "off");
    await flushPromises();

    expect(text(wrapper, "default-Commented")).toContain("Off");
    expect(text(wrapper, "mine-Commented")).toContain("Default (Off)");
    wrapper.unmount();
  });
});
