import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, RouterLinkStub, type VueWrapper } from "@vue/test-utils";
import McpConnectionsSection from "@/components/settings/McpConnectionsSection.vue";
import McpSettingsSection from "@/components/settings/McpSettingsSection.vue";
import McpWorkspaceConnectionsSection from "@/components/settings/McpWorkspaceConnectionsSection.vue";
import { createPinia, setActivePinia } from "pinia";
import { useAuthStore } from "@/stores/auth";
import type { Me } from "@/services/auth";
import { Select } from "@/components/ui/select";
import { mcpService, type McpConnection, type McpWorkspaceConnection } from "@/services/mcp";
import { workspaceService } from "@/services/workspace";

vi.mock("@/services/mcp", () => ({ mcpService: { mine: vi.fn(), disconnect: vi.fn(), all: vi.fn(), disconnectAny: vi.fn() } }));
vi.mock("@/services/workspace", () => ({ workspaceService: { settings: vi.fn(), setMcpEnabled: vi.fn() } }));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const settings = (mcpEnabled: boolean) => ({ name: "Acme", timeZone: "Europe/Brussels", logoUrl: null, mcpEnabled });
const connection = (over: Partial<McpConnection> = {}): McpConnection => ({
  id: "c1", clientName: "Claude", redirectHost: "claude.ai", canWrite: false, createdAt: "2026-12-20T10:00:00Z", lastUsedAt: null, calls: [], ...over,
});

const me: Me = {
  id: "1", email: "a@example.test", displayName: "A", workspaceRole: "Member", workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true,
};
const theirs = (over: Partial<McpWorkspaceConnection> = {}): McpWorkspaceConnection => ({
  id: "c1", userId: "u1", userName: "Ann", userEmail: "ann@example.test", clientName: "Claude", redirectHost: "claude.ai", canWrite: true,
  createdAt: "2026-12-20T10:00:00Z", lastUsedAt: null, ...over,
});

let wrapper: VueWrapper | undefined;
async function show(component: unknown) {
  wrapper = mount(component as never, { attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } });
  await flushPromises();
  return wrapper;
}

describe("AI assistants in Settings (#156)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    setActivePinia(createPinia());
  });
  afterEach(() => wrapper?.unmount());

  it("the admin's switch shows what the server has and saves a change", async () => {
    vi.mocked(workspaceService.settings).mockResolvedValue(settings(false));
    vi.mocked(workspaceService.setMcpEnabled).mockResolvedValue(settings(true));
    const w = await show(McpSettingsSection);
    expect(w.findComponent(Select).props("modelValue")).toBe("off");

    w.findComponent(Select).vm.$emit("update:modelValue", "on");
    await flushPromises();

    expect(workspaceService.setMcpEnabled).toHaveBeenCalledExactlyOnceWith(true);
    expect(w.findComponent(Select).props("modelValue")).toBe("on");
  });

  it("a failed save leaves the switch where it was", async () => {
    vi.mocked(workspaceService.settings).mockResolvedValue(settings(true));
    vi.mocked(workspaceService.setMcpEnabled).mockRejectedValue(new Error("offline"));
    const w = await show(McpSettingsSection);

    w.findComponent(Select).vm.$emit("update:modelValue", "off");
    await flushPromises();

    expect(w.findComponent(Select).props("modelValue")).toBe("on");
    expect(error).toHaveBeenCalledOnce();
  });

  it.each([
    [[], "A Workspace Admin can switch them on."],
    [["WorkspaceManageSettings"], "You can switch them on under Workspace, AI assistants."],
  ] as const)("while switched off, says so and who can change it, without the address or connections (#164)", async (permissions, says) => {
    useAuthStore().user = { ...me, workspacePermissions: [...permissions] };
    vi.mocked(mcpService.mine).mockResolvedValue({ enabled: false, url: "https://k.test/api/mcp", connections: [connection()] });
    const w = await show(McpConnectionsSection);
    expect(w.get("[data-testid=mcp-off]").text()).toContain(says);
    expect(w.find("[data-testid=mcp-url]").exists()).toBe(false);
    expect(w.find("[data-testid=mcp-connection]").exists()).toBe(false);
  });

  it("Account shows the address, what each connection may do, and its changes and errors", async () => {
    vi.mocked(mcpService.mine).mockResolvedValue({
      enabled: true,
      url: "https://k.test/api/mcp",
      connections: [
        connection({
          canWrite: true,
          calls: [
            { at: "2026-12-20T11:00:00Z", tool: "move_ticket", target: "SOC-001", error: "Column not found." },
            { at: "2026-12-20T10:30:00Z", tool: "create_ticket", target: "SOC", error: null },
          ],
        }),
      ],
    });
    const w = await show(McpConnectionsSection);

    expect((w.get("[data-testid=mcp-url]").element as HTMLInputElement).value).toBe("https://k.test/api/mcp");
    expect(w.get("[data-testid=mcp-connection]").text()).toContain("Can read and make changes");
    const calls = w.findAll("[data-testid=mcp-call]").map((c) => c.text());
    expect(calls[0]).toContain("Failed: move ticket · SOC-001");
    expect(calls[0]).toContain("Column not found.");
    expect(calls[1]).toContain("Created a ticket · SOC");
  });

  it("disconnects only after confirming, and only that one", async () => {
    vi.mocked(mcpService.mine).mockResolvedValue({ enabled: true, url: "u", connections: [connection(), connection({ id: "c2", clientName: "Other" })] });
    vi.mocked(mcpService.disconnect).mockResolvedValue();
    const w = await show(McpConnectionsSection);

    await w.get("[data-testid=mcp-disconnect]").trigger("click");
    await flushPromises();
    expect(mcpService.disconnect).not.toHaveBeenCalled();
    document.querySelector<HTMLElement>("[data-testid=mcp-disconnect-confirm]")!.click();
    await flushPromises();

    expect(mcpService.disconnect).toHaveBeenCalledExactlyOnceWith("c1");
    expect(w.findAll("[data-testid=mcp-connection]").map((c) => c.text())).toEqual([expect.stringContaining("Other")]);
  });

  it("admins see whose assistant is connected, without what it did (#164)", async () => {
    vi.mocked(mcpService.all).mockResolvedValue([theirs(), theirs({ id: "c2", userName: "Bob", canWrite: false, lastUsedAt: "2026-12-20T11:00:00Z" })]);
    const w = await show(McpWorkspaceConnectionsSection);

    const rows = w.findAll("[data-testid=workspace-mcp-connection]").map((r) => r.text());
    expect(rows[0]).toContain("Ann · Claude");
    expect(rows[0]).toContain("Can read and make changes");
    expect(rows[1]).toContain("Bob");
    expect(rows[1]).toContain("Can only read");
  });

  it("says so when nobody has connected one", async () => {
    vi.mocked(mcpService.all).mockResolvedValue([]);
    expect((await show(McpWorkspaceConnectionsSection)).find("[data-testid=workspace-mcp-none]").exists()).toBe(true);
  });

  it("an admin disconnects someone's assistant only after confirming, and only that one", async () => {
    vi.mocked(mcpService.all).mockResolvedValue([theirs(), theirs({ id: "c2", userName: "Bob" })]);
    vi.mocked(mcpService.disconnectAny).mockResolvedValue();
    const w = await show(McpWorkspaceConnectionsSection);

    await w.findAll("[data-testid=workspace-mcp-disconnect]")[1]!.trigger("click");
    await flushPromises();
    expect(mcpService.disconnectAny).not.toHaveBeenCalled();
    document.querySelector<HTMLElement>("[data-testid=workspace-mcp-disconnect-confirm]")!.click();
    await flushPromises();

    expect(mcpService.disconnectAny).toHaveBeenCalledExactlyOnceWith("c2");
    expect(w.findAll("[data-testid=workspace-mcp-connection]").map((c) => c.text())).toEqual([expect.stringContaining("Ann")]);
    expect(success).toHaveBeenCalledWith("Claude of Bob disconnected");
  });
});
