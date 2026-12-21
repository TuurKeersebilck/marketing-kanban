import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, RouterLinkStub, type VueWrapper } from "@vue/test-utils";
import McpConnectionsSection from "@/components/settings/McpConnectionsSection.vue";
import McpSettingsSection from "@/components/settings/McpSettingsSection.vue";
import { Select } from "@/components/ui/select";
import { mcpService, type McpConnection } from "@/services/mcp";
import { workspaceService } from "@/services/workspace";

vi.mock("@/services/mcp", () => ({ mcpService: { mine: vi.fn(), disconnect: vi.fn() } }));
vi.mock("@/services/workspace", () => ({ workspaceService: { settings: vi.fn(), setMcpEnabled: vi.fn() } }));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const settings = (mcpEnabled: boolean) => ({ name: "Acme", timeZone: "Europe/Brussels", logoUrl: null, mcpEnabled });
const connection = (over: Partial<McpConnection> = {}): McpConnection => ({
  id: "c1", clientName: "Claude", redirectHost: "claude.ai", canWrite: false, createdAt: "2026-12-20T10:00:00Z", lastUsedAt: null, calls: [], ...over,
});

let wrapper: VueWrapper | undefined;
async function show(component: typeof McpSettingsSection | typeof McpConnectionsSection) {
  wrapper = mount(component as never, { attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } });
  await flushPromises();
  return wrapper;
}

describe("AI assistants in Settings (#156)", () => {
  beforeEach(() => vi.resetAllMocks());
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

  it("Account shows nothing while assistants are switched off", async () => {
    vi.mocked(mcpService.mine).mockResolvedValue({ enabled: false, url: "https://k.test/api/mcp", connections: [connection()] });
    expect((await show(McpConnectionsSection)).find("[data-testid=account-mcp]").exists()).toBe(false);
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
});
