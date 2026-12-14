import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import HomeView from "@/views/HomeView.vue";
import { boardService, type BoardOverview } from "@/services/boards";
import { useAuthStore } from "@/stores/auth";

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { overview: vi.fn(), list: vi.fn() },
}));

const href = (to: string | { path: string; query: Record<string, string> }) =>
  typeof to === "string" ? to : `${to.path}?${Object.entries(to.query).map(([k, v]) => `${k}=${v}`).join("&")}`;
const RouterLink = { props: ["to"], setup: () => ({ href }), template: `<a :data-to="href(to)"><slot /></a>` };
const mountView = () =>
  mount(HomeView, { global: { stubs: { RouterLink, CreateBoardDialog: { template: "<div data-testid=create-dialog />" } } } });

const board = (over: Partial<BoardOverview>): BoardOverview => ({
  id: "b1", name: "Social Media", prefix: "SOC", backlog: 0, open: 0, done: 0, mine: 0, overdue: 0, ...over,
});

describe("HomeView", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    setActivePinia(createPinia());
    useAuthStore().user = { id: "ann", displayName: "Ann", workspacePermissions: [] } as never;
  });

  it("lists boards with counts, and the counts link to the filtered board", async () => {
    vi.mocked(boardService.overview).mockResolvedValue([
      board({ open: 5, done: 2, backlog: 3, mine: 2, overdue: 1 }),
      board({ id: "b2", name: "Website", prefix: "WEB" }),
    ]);
    const wrapper = mountView();
    await flushPromises();

    const soc = wrapper.get("[data-testid=home-board-SOC]");
    expect(soc.text()).toContain("Social Media");
    expect(soc.get("[data-testid=home-board-counts]").text()).toBe("5 open · 2 done · 3 in backlog");
    expect(soc.get("a").attributes("data-to")).toBe("/b/SOC");
    expect(soc.get("[data-testid=home-board-mine]").text()).toBe("2 open tickets assigned to you");
    expect(soc.get("[data-testid=home-board-mine]").attributes("data-to")).toBe("/b/SOC?assignee=me");
    expect(soc.get("[data-testid=home-board-overdue]").attributes("data-to")).toBe("/b/SOC?due=overdue");

    const web = wrapper.get("[data-testid=home-board-WEB]");
    expect(web.get("[data-testid=home-board-counts]").text()).toBe("0 open · 0 done");
    expect(web.find("[data-testid=home-board-mine]").exists()).toBe(false);
    expect(web.find("[data-testid=home-board-overdue]").exists()).toBe(false);
    expect(wrapper.find("[data-testid=home-create-board]").exists()).toBe(false);
  });

  it("greets you and sums what needs you over the boards", async () => {
    vi.mocked(boardService.overview).mockResolvedValue([
      board({ open: 5, done: 2, mine: 2, overdue: 1 }),
      board({ id: "b2", name: "Website", prefix: "WEB", open: 1, mine: 1 }),
    ]);
    const wrapper = mountView();
    await flushPromises();

    expect(wrapper.get("[data-testid=home-greeting]").text()).toContain("Ann");
    expect(wrapper.get("[data-testid=home-glance-mine]").text()).toContain("3");
    expect(wrapper.get("[data-testid=home-glance-mine]").attributes("data-to")).toBe("/my-tasks");
    expect(wrapper.get("[data-testid=home-glance-overdue]").text()).toContain("1");
  });

  it("without boards, someone who may create one gets the button", async () => {
    useAuthStore().user = { id: "ann", workspacePermissions: ["BoardCreate"] } as never;
    vi.mocked(boardService.overview).mockResolvedValue([]);
    const wrapper = mountView();
    await flushPromises();

    expect(wrapper.find("[data-testid=home-empty-create]").exists()).toBe(true);
    expect(wrapper.find("[data-testid=home-create-board]").exists()).toBe(true);
    expect(wrapper.find("[data-testid=home-empty]").exists()).toBe(false);
  });

  it("without boards, a member is told to ask an admin", async () => {
    vi.mocked(boardService.overview).mockResolvedValue([]);
    const wrapper = mountView();
    await flushPromises();

    expect(wrapper.get("[data-testid=home-empty]").text()).toContain("Ask a workspace admin");
    expect(wrapper.find("[data-testid=home-create-board]").exists()).toBe(false);
  });

  it("shows the error with a retry", async () => {
    vi.mocked(boardService.overview).mockRejectedValueOnce(new Error("down")).mockResolvedValue([board({})]);
    const wrapper = mountView();
    await flushPromises();
    expect(wrapper.find("[data-testid=home-board-SOC]").exists()).toBe(false);

    await wrapper.get("button").trigger("click");
    await flushPromises();
    expect(wrapper.find("[data-testid=home-board-SOC]").exists()).toBe(true);
  });
});
