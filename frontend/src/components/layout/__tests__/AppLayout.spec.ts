import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { beforeEach, describe, expect, it, vi } from "vitest";
import App from "@/App.vue";
import { routes } from "@/router";
import { boardService } from "@/services/boards";
import { useWorkspaceStore } from "@/stores/workspace";
import { pageTitleOverride } from "@/composables/usePageTitle";
import type { RouteRecordRaw } from "vue-router";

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

  it("has the calendar of all boards in the sidebar (#256)", async () => {
    const { wrapper, router } = await mountAt("/");
    const link = wrapper.get("[data-testid=calendar-link]");
    expect(link.attributes("href")).toBe("/calendar");
    expect(router.resolve("/calendar").name).toBe("calendar");
    expect(router.resolve("/b/SOC/calendar")).toMatchObject({ name: "board-calendar", params: { prefix: "SOC" } });
    expect(router.resolve("/b/SOC/calendar/SOC-012")).toMatchObject({ name: "board-calendar", params: { ticketKey: "SOC-012" } });
    wrapper.unmount();
  });

  it("reads the boards again when you come back to the tab (#219)", async () => {
    const { wrapper } = await mountAt("/");
    vi.mocked(boardService.list).mockResolvedValueOnce([{ id: "1", name: "Just added", prefix: "NEW", isArchived: false }]);
    document.dispatchEvent(new Event("visibilitychange"));
    await flushPromises();

    expect(wrapper.text()).toContain("Just added");
    wrapper.unmount();
  });

  it("on a board, shows the title in the bar until the board's own header is there", async () => {
    // The board view itself is stubbed: this is about the bar. The view sets the override once the board has loaded.
    const stubBoard = (list: RouteRecordRaw[]): RouteRecordRaw[] =>
      list.map((r) => ({ ...r, ...(r.name === "board" ? { component: { template: "<div />" } } : {}), children: r.children && stubBoard(r.children) }) as RouteRecordRaw);
    setActivePinia(createPinia());
    const router = createRouter({ history: createMemoryHistory(), routes: stubBoard(routes) });
    await router.push("/b/SOC");
    await router.isReady();
    const wrapper = mount(App, { global: { plugins: [router] }, attachTo: document.body });
    await flushPromises();
    const title = () => wrapper.get("[data-testid='page-title']");

    expect(title().classes()).not.toContain("sr-only");
    pageTitleOverride.value = "Social Media";
    await flushPromises();
    expect(title().text()).toBe("Social Media");
    expect(title().classes()).toContain("sr-only");
    pageTitleOverride.value = null;
    wrapper.unmount();
  });

  it("shows the not-found page for unknown routes", async () => {
    const { wrapper } = await mountAt("/does/not/exist");

    expect(wrapper.find("[data-testid='page-title']").text()).toBe("Not found");
    expect(wrapper.text()).toContain("Page not found");
    wrapper.unmount();
  });
});
