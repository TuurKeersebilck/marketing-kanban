import { beforeEach, describe, expect, it, vi } from "vitest";
import { versionLabel } from "@/lib/version";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import App from "@/App.vue";
import { routes } from "@/router";
import { browser } from "@/router/guards";
import { authService } from "@/services/auth";
import { useAuthStore } from "@/stores/auth";

vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));
// The bell (#95) in the layout loads the inbox and opens the live connection: neither exists here.
vi.mock("@/services/inbox", () => ({
  inboxService: { get: vi.fn().mockResolvedValue({ items: [], unread: 0 }), read: vi.fn(), readAll: vi.fn() },
}));
vi.mock("@/services/live", async (orig) => ({ ...(await orig<typeof import("@/services/live")>()), watchInbox: () => () => {} }));
vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { list: vi.fn(() => Promise.resolve([])) },
}));
vi.mock("@/services/workspace", async (orig) => ({
  ...(await orig<typeof import("@/services/workspace")>()),
  workspaceService: { info: vi.fn(() => Promise.resolve({ name: "Marketing Kanban", logoUrl: null })) },
}));

const me = { id: "1", email: "ann@example.test", displayName: "Ann Smith", workspaceRole: "Member" as const, workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true };

async function signedInApp() {
  const pinia = createPinia();
  setActivePinia(pinia);
  vi.mocked(authService.login).mockResolvedValue(me);
  await useAuthStore().login("ann@example.test", "pw");
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push("/settings");
  return mount(App, { global: { plugins: [pinia, router] }, attachTo: document.body });
}

describe("profile menu", () => {
  beforeEach(() => vi.resetAllMocks());

  it("shows who is signed in", async () => {
    const wrapper = await signedInApp();
    expect(wrapper.get("[data-testid=profile-menu]").text()).toContain("Ann Smith");
    expect(wrapper.get("[data-testid=profile-menu]").text()).toContain("AS");
    wrapper.unmount();
  });

  it.each([
    ["succeeds", () => vi.mocked(authService.logout).mockResolvedValue()],
    ["fails", () => vi.mocked(authService.logout).mockRejectedValue(new Error("network"))],
  ])("sign out reloads into login when the request %s", async (_, arrange) => {
    const assign = vi.spyOn(browser, "assign").mockImplementation(() => {});
    arrange();
    const wrapper = await signedInApp();

    await wrapper.get("[data-testid=profile-menu]").trigger("keydown", { key: "Enter" });
    await flushPromises();
    const item = document.querySelector<HTMLElement>("[data-testid=sign-out]");
    expect(item).not.toBeNull();
    // The version this installation runs, under Sign out (#167).
    expect(document.querySelector("[data-testid=app-version]")?.textContent).toBe(`Version ${versionLabel}`);
    item!.click();
    await flushPromises();

    expect(assign).toHaveBeenCalledWith("/login");
    expect(useAuthStore().user).toBeNull();
    wrapper.unmount();
  });
});
