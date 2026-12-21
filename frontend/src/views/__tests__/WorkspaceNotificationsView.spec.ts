import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import WorkspaceNotificationsView from "@/views/WorkspaceNotificationsView.vue";
import { notificationService } from "@/services/notifications";
import { settingsService } from "@/services/settings";

vi.mock("@/services/notifications", async (orig) => ({
  ...(await orig<typeof import("@/services/notifications")>()),
  notificationService: { defaults: vi.fn(), setDefault: vi.fn(), mine: vi.fn(), setMine: vi.fn() },
}));
vi.mock("@/services/settings", () => ({ settingsService: { sendTestEmail: vi.fn() } }));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const defaults = (off: string[] = []) =>
  (["Assigned", "StatusChanged", "DueDateChanged", "Commented"] as const).map((event) => ({ event, enabled: !off.includes(event) }));

async function mountView() {
  const wrapper = mount(WorkspaceNotificationsView, { global: { stubs: { SettingsNav: true } } });
  await flushPromises();
  return wrapper;
}
type Vm = { setDefault: (e: string, v: unknown) => Promise<void> };
const text = (wrapper: ReturnType<typeof mount>, testid: string) => wrapper.get(`[data-testid=${testid}]`).text();

/** Settings → Workspace → Notifications (#164). The route keeps people without the permission out (guards.spec). */
describe("WorkspaceNotificationsView", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(notificationService.defaults).mockResolvedValue(defaults(["DueDateChanged"]));
  });

  it("shows the defaults for everyone", async () => {
    const wrapper = await mountView();
    expect(text(wrapper, "default-Assigned")).toContain("On");
    expect(text(wrapper, "default-DueDateChanged")).toContain("Off");
    expect(notificationService.mine).not.toHaveBeenCalled();
  });

  it("saves a default", async () => {
    vi.mocked(notificationService.setDefault).mockResolvedValue(defaults(["Assigned", "DueDateChanged"]));
    const wrapper = await mountView();

    await (wrapper.vm as unknown as Vm).setDefault("Assigned", "off");
    await flushPromises();

    expect(notificationService.setDefault).toHaveBeenCalledWith("Assigned", false);
    expect(text(wrapper, "default-Assigned")).toContain("Off");
  });

  it("takes other defaults another admin changed meanwhile from the answer", async () => {
    vi.mocked(notificationService.setDefault).mockResolvedValue(defaults(["Assigned", "DueDateChanged", "Commented"]));
    const wrapper = await mountView();

    await (wrapper.vm as unknown as Vm).setDefault("Assigned", "off");
    await flushPromises();

    expect(text(wrapper, "default-Commented")).toContain("Off");
  });

  it("puts a default back when saving fails", async () => {
    vi.mocked(notificationService.setDefault).mockRejectedValue({ isAxiosError: true, response: { status: 500, data: { code: "X", message: "Boom" } } });
    const wrapper = await mountView();

    await (wrapper.vm as unknown as Vm).setDefault("Assigned", "off");
    await flushPromises();

    expect(error).toHaveBeenCalledWith("Boom");
    expect(text(wrapper, "default-Assigned")).toContain("On");
  });

  it("sends a test email and says where it went", async () => {
    vi.mocked(settingsService.sendTestEmail).mockResolvedValue({ to: "a@example.test" });
    const wrapper = await mountView();

    await wrapper.get("[data-testid=send-test-email]").trigger("click");
    await flushPromises();

    expect(settingsService.sendTestEmail).toHaveBeenCalledOnce();
    expect(success).toHaveBeenCalledWith("Test email on its way to a@example.test");
  });
});
