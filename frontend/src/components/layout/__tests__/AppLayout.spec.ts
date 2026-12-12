import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { beforeEach, describe, expect, it, vi } from "vitest";
import App from "@/App.vue";
import { routes } from "@/router";
import { useWorkspaceStore } from "@/stores/workspace";

// The bell (#95) in the layout loads the inbox and opens the live connection: neither exists here.
vi.mock("@/services/inbox", () => ({
  inboxService: { get: vi.fn().mockResolvedValue({ items: [], unread: 0 }), read: vi.fn(), readAll: vi.fn() },
}));
vi.mock("@/services/live", async (orig) => ({ ...(await orig<typeof import("@/services/live")>()), watchInbox: () => () => {} }));
vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { list: vi.fn().mockResolvedValue([]) },
}));
vi.mock("@/services/workspace", async (orig) => ({
  ...(await orig<typeof import("@/services/workspace")>()),
  workspaceService: { info: vi.fn().mockResolvedValue({ name: "Marketing Kanban", logoUrl: null }) },
}));

async function mountAt(path: string) {
  const pinia = createPinia();
  setActivePinia(pinia);
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push(path);
  await router.isReady();
  const wrapper = mount(App, { global: { plugins: [pinia, router] }, attachTo: document.body });
  await flushPromises();
  return { wrapper, router };
}

describe("app shell", () => {
  beforeEach(() => {
    window.matchMedia = vi.fn().mockReturnValue({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn() }) as never;
  });

  it("shows the workspace name, the page title and the empty boards state", async () => {
    const { wrapper } = await mountAt("/");

    expect(wrapper.find("[data-testid='workspace-name']").text()).toBe("Marketing Kanban");
    expect(wrapper.find("[data-testid='page-title']").text()).toBe("Home");
    expect(wrapper.find("[data-testid='no-boards']").exists()).toBe(true);
    wrapper.unmount();
  });

  it("lists boards from the store instead of the empty state", async () => {
    const { wrapper } = await mountAt("/");
    useWorkspaceStore().allBoards = [{ id: "1", name: "Social Media", prefix: "SOC", isArchived: false }];
    await flushPromises();

    expect(wrapper.text()).toContain("Social Media");
    expect(wrapper.find("[data-testid='no-boards']").exists()).toBe(false);
    wrapper.unmount();
  });

  it("shows the not-found page for unknown routes", async () => {
    const { wrapper } = await mountAt("/does/not/exist");

    expect(wrapper.find("[data-testid='page-title']").text()).toBe("Not found");
    expect(wrapper.text()).toContain("Page not found");
    wrapper.unmount();
  });
});
