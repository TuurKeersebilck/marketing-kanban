import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import SettingsView from "@/views/SettingsView.vue";
import { useAuthStore } from "@/stores/auth";
import { authService, type Me } from "@/services/auth";
import { settingsService } from "@/services/settings";

vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));
vi.mock("@/services/settings", () => ({ settingsService: { sendTestEmail: vi.fn() } }));
vi.mock("@/services/workspace", async (orig) => ({
  ...(await orig<typeof import("@/services/workspace")>()),
  workspaceService: {
    info: vi.fn(),
    settings: vi.fn().mockResolvedValue({ name: "Acme", timeZone: "Europe/Brussels", logoUrl: null, mcpEnabled: false }),
    update: vi.fn(),
    uploadLogo: vi.fn(),
    removeLogo: vi.fn(),
  },
}));
const success = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error: vi.fn() }) }));

async function mountAs(permissions: Me["workspacePermissions"]) {
  setActivePinia(createPinia());
  vi.mocked(authService.login).mockResolvedValue({
    id: "1", email: "a@example.test", displayName: "A", workspaceRole: "Admin", workspacePermissions: permissions, workspaceTimeZone: "Europe/Brussels", avatarUrl: null,
  });
  await useAuthStore().login("a@example.test", "pw");
  return mount(SettingsView);
}

describe("SettingsView email section", () => {
  beforeEach(() => vi.clearAllMocks());

  it("is hidden without the settings permission", async () => {
    const wrapper = await mountAs([]);
    expect(wrapper.find("[data-testid=email-settings]").exists()).toBe(false);
  });

  it("sends a test email and says where it went", async () => {
    vi.mocked(settingsService.sendTestEmail).mockResolvedValue({ to: "a@example.test" });
    const wrapper = await mountAs(["WorkspaceManageSettings"]);

    await wrapper.get("[data-testid=send-test-email]").trigger("click");
    await flushPromises();

    expect(settingsService.sendTestEmail).toHaveBeenCalledOnce();
    expect(success).toHaveBeenCalledWith("Test email on its way to a@example.test");
  });
});
