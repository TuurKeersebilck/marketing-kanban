import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import WorkspaceSettingsSection from "@/components/settings/WorkspaceSettingsSection.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { workspaceService } from "@/services/workspace";

vi.mock("@/services/workspace", async (orig) => ({
  ...(await orig<typeof import("@/services/workspace")>()),
  workspaceService: { info: vi.fn(), settings: vi.fn(), update: vi.fn(), uploadLogo: vi.fn(), removeLogo: vi.fn() },
}));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const current = { name: "Acme", timeZone: "Europe/Brussels", logoUrl: null, mcpEnabled: false };

async function mountSection() {
  setActivePinia(createPinia());
  const wrapper = mount(WorkspaceSettingsSection, { attachTo: document.body });
  await flushPromises();
  return wrapper;
}

function pick(wrapper: ReturnType<typeof mount>, file: File) {
  const input = wrapper.get("[data-testid=logo-input]").element as HTMLInputElement;
  Object.defineProperty(input, "files", { value: [file], configurable: true });
  return wrapper.get("[data-testid=logo-input]").trigger("change");
}

describe("WorkspaceSettingsSection", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(workspaceService.settings).mockResolvedValue(current);
  });

  it("saves the name on blur and updates the sidebar", async () => {
    vi.mocked(workspaceService.update).mockResolvedValue({ ...current, name: "Acme Marketing" });
    const wrapper = await mountSection();

    const input = wrapper.get("[data-testid=workspace-name-input]");
    await input.setValue("  Acme Marketing ");
    await flushPromises();
    await input.trigger("blur");
    await flushPromises();

    expect(workspaceService.update).toHaveBeenCalledWith("Acme Marketing", "Europe/Brussels");
    expect(useWorkspaceStore().name).toBe("Acme Marketing");
    wrapper.unmount();
  });

  it("saves once when Enter is followed by blur", async () => {
    let resolve!: (v: typeof current) => void;
    vi.mocked(workspaceService.update).mockReturnValue(new Promise((r) => (resolve = r)));
    const wrapper = await mountSection();

    const input = wrapper.get("[data-testid=workspace-name-input]");
    await input.setValue("Acme Marketing");
    await flushPromises();
    await input.trigger("keydown", { key: "Enter" });
    await input.trigger("blur");
    resolve({ ...current, name: "Acme Marketing" });
    await flushPromises();

    expect(workspaceService.update).toHaveBeenCalledOnce();
    wrapper.unmount();
  });

  it("keeps a name typed while a save is on its way, and saves it next", async () => {
    let resolveFirst!: (v: typeof current) => void;
    vi.mocked(workspaceService.update)
      .mockReturnValueOnce(new Promise((r) => (resolveFirst = r)))
      .mockResolvedValueOnce({ ...current, name: "Acme Marketing Team" });
    const wrapper = await mountSection();
    const input = wrapper.get("[data-testid=workspace-name-input]");

    await input.setValue("Acme Marketing");
    await flushPromises();
    await input.trigger("blur");
    await input.setValue("Acme Marketing Team"); // typed while the first save is in flight
    await flushPromises();
    await input.trigger("blur");
    resolveFirst({ ...current, name: "Acme Marketing" });
    await flushPromises();

    expect((input.element as HTMLInputElement).value).toBe("Acme Marketing Team");
    expect(workspaceService.update).toHaveBeenNthCalledWith(2, "Acme Marketing Team", "Europe/Brussels");
    expect(useWorkspaceStore().name).toBe("Acme Marketing Team");
    wrapper.unmount();
  });

  it("doesn't save an empty or unchanged name", async () => {
    const wrapper = await mountSection();
    const input = wrapper.get("[data-testid=workspace-name-input]");

    await input.trigger("blur");
    await input.setValue("   ");
    await flushPromises();
    await input.trigger("blur");
    await flushPromises();

    expect(workspaceService.update).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("Enter a name.");
    wrapper.unmount();
  });

  it("refuses an SVG or a too large file before uploading", async () => {
    const wrapper = await mountSection();

    await pick(wrapper, new File(["<svg/>"], "logo.svg", { type: "image/svg+xml" }));
    await pick(wrapper, new File([new Uint8Array(2 * 1024 * 1024 + 1)], "big.png", { type: "image/png" }));
    await flushPromises();

    expect(workspaceService.uploadLogo).not.toHaveBeenCalled();
    expect(error).toHaveBeenCalledWith("Use a PNG, JPEG or WebP image.");
    expect(error).toHaveBeenCalledWith("The logo can be at most 2 MB.");
    wrapper.unmount();
  });

  it("uploads a logo and shows it in the sidebar", async () => {
    vi.mocked(workspaceService.uploadLogo).mockResolvedValue({ ...current, logoUrl: "/api/workspace/logo?v=1" });
    const wrapper = await mountSection();

    await pick(wrapper, new File(["png"], "logo.png", { type: "image/png" }));
    await flushPromises();

    expect(workspaceService.uploadLogo).toHaveBeenCalledOnce();
    expect(useWorkspaceStore().logoUrl).toBe("/api/workspace/logo?v=1");
    expect(wrapper.find("[data-testid=logo-remove]").exists()).toBe(true);
    wrapper.unmount();
  });
});
