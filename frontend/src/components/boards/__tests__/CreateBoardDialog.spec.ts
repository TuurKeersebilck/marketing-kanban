import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { AxiosError, AxiosHeaders } from "axios";
import CreateBoardDialog from "@/components/boards/CreateBoardDialog.vue";
import { routes } from "@/router";
import { useWorkspaceStore } from "@/stores/workspace";
import { boardService } from "@/services/boards";

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { create: vi.fn() },
}));
const success = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error: vi.fn() }) }));

const inBody = <T extends HTMLElement>(selector: string) => document.querySelector<T>(selector)!;

async function type(selector: string, value: string) {
  const input = inBody<HTMLInputElement>(selector);
  input.value = value;
  input.dispatchEvent(new Event("input"));
  await flushPromises();
}

async function mountDialog() {
  const pinia = createPinia();
  setActivePinia(pinia);
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push("/");
  const wrapper = mount(CreateBoardDialog, { props: { open: true }, global: { plugins: [pinia, router] }, attachTo: document.body });
  await flushPromises();
  return { wrapper, router };
}

describe("CreateBoardDialog", () => {
  beforeEach(() => vi.clearAllMocks());

  it("suggests a prefix from the name until the prefix is typed", async () => {
    const { wrapper } = await mountDialog();

    await type("[data-testid=board-name]", "Social media");
    expect(inBody<HTMLInputElement>("[data-testid=board-prefix]").value).toBe("SM");

    await type("[data-testid=board-prefix]", "so-c1");
    await type("[data-testid=board-name]", "Social media team");
    expect(inBody<HTMLInputElement>("[data-testid=board-prefix]").value).toBe("SOC");
    wrapper.unmount();
  });

  it("creates the board, adds it to the sidebar and opens it", async () => {
    vi.mocked(boardService.create).mockResolvedValue({
      id: "b1", name: "Social media", subtitle: null, prefix: "SM", isArchived: false, prefixLocked: false, fields: [], columns: [], permissions: [],
    });
    const { wrapper, router } = await mountDialog();

    await type("[data-testid=board-name]", "Social media");
    inBody("[data-testid=create-board-submit]").click();
    await flushPromises();

    expect(boardService.create).toHaveBeenCalledWith("Social media", "SM");
    expect(useWorkspaceStore().boards.map((b) => b.prefix)).toEqual(["SM"]);
    await vi.waitFor(() => expect(router.currentRoute.value.path).toBe("/b/SM"), { timeout: 10_000 }); // lazy route component
    wrapper.unmount();
  });

  it("shows a taken prefix next to the prefix field", async () => {
    vi.mocked(boardService.create).mockRejectedValue(
      new AxiosError("Conflict", "ERR", undefined, undefined, {
        status: 409, data: { code: "PREFIX_TAKEN", message: "Another board already uses the prefix SM." },
        statusText: "Conflict", headers: {}, config: { headers: new AxiosHeaders() },
      }),
    );
    const { wrapper } = await mountDialog();

    await type("[data-testid=board-name]", "Social media");
    inBody("[data-testid=create-board-submit]").click();
    await flushPromises();

    expect(inBody("[data-testid=prefix-error]").textContent).toContain("already uses the prefix SM");
    wrapper.unmount();
  });

  it("doesn't send an invalid prefix", async () => {
    const { wrapper } = await mountDialog();

    await type("[data-testid=board-name]", "X");
    inBody("[data-testid=create-board-submit]").click();
    await flushPromises();

    expect(boardService.create).not.toHaveBeenCalled();
    expect(inBody("[data-testid=prefix-error]").textContent).toContain("2 to 6 letters");
    wrapper.unmount();
  });
});
