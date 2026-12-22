import { beforeEach, describe, expect, it, vi } from "vitest";
import { queryClient } from "@/lib/queryClient";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import HomeView from "@/views/HomeView.vue";
import { boardService, type BoardOverview } from "@/services/boards";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";
import { myTasksService } from "@/services/myTasks";

vi.mock("@/services/boards", async (orig) => {
  const service = { overview: vi.fn(), list: vi.fn() };
  return {
    ...(await orig<typeof import("@/services/boards")>()),
    boardService: service,
    boardOverviewQuery: { queryKey: ["boards", "overview"], queryFn: () => service.overview() },
  };
});
// The real TanStack client (#166) on top of the mocked requests.
vi.mock("@/services/myTasks", () => {
  const service = { get: vi.fn() };
  return { myTasksService: service, myTasksQuery: { queryKey: ["me", "tasks"], queryFn: () => service.get() } };
});

const href = (to: string | { path: string; query: Record<string, string> }) =>
  typeof to === "string" ? to : `${to.path}?${Object.entries(to.query).map(([k, v]) => `${k}=${v}`).join("&")}`;
const RouterLink = { props: ["to"], setup: () => ({ href }), template: `<a :data-to="href(to)"><slot /></a>` };
const mountView = () =>
  mount(HomeView, {
    global: { stubs: { RouterLink, CreateBoardDialog: { template: "<div data-testid=create-dialog />" } } },
  });

const board = (over: Partial<BoardOverview>): BoardOverview => ({
  id: "b1", name: "Social Media", prefix: "SOC", backlog: 0, open: 0, done: 0, mine: 0, overdue: 0, ...over,
});

describe("HomeView", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    queryClient.clear();
    setActivePinia(createPinia());
    useAuthStore().user = { id: "ann", displayName: "Ann", workspacePermissions: [] } as never;
    // My tasks failing: the tile falls back to the boards' own count (most tests are about the boards).
    vi.mocked(myTasksService.get).mockRejectedValue(new Error("down"));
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

  it("counts what is assigned to you like My tasks, the backlog included", async () => {
    // The boards count 2 (on the board only); My tasks has 4 open tickets, 2 of them in a backlog.
    vi.mocked(boardService.overview).mockResolvedValue([board({ open: 5, mine: 2 })]);
    vi.mocked(myTasksService.get).mockResolvedValue({ boards: [], tickets: [{}, {}, {}, {}] } as never);
    const wrapper = mountView();
    await flushPromises();

    expect(wrapper.get("[data-testid=home-glance-mine]").text()).toContain("4");
    expect(wrapper.text()).toContain("4 open tickets are assigned to you");
    // The board's chip links to the board filtered to you, so it keeps the board's count.
    expect(wrapper.get("[data-testid=home-board-mine]").text()).toBe("2 open tickets assigned to you");
  });

  it("greets by the workspace's time of day, not the browser's", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-12-14T23:30:00Z"));
    try {
      vi.mocked(boardService.overview).mockResolvedValue([board({})]);
      useAuthStore().user = { id: "ann", displayName: "Ann", workspacePermissions: [], workspaceTimeZone: "America/New_York" } as never;
      let wrapper = mountView();
      await flushPromises();
      expect(wrapper.get("[data-testid=home-greeting]").text()).toBe("Good evening, Ann");
      expect(wrapper.get("[data-testid=home-date]").text()).toBe("Monday 14 December");
      wrapper.unmount();

      useAuthStore().user = { id: "ann", displayName: "Ann", workspacePermissions: [], workspaceTimeZone: "Europe/Brussels" } as never;
      wrapper = mountView();
      await flushPromises();
      expect(wrapper.get("[data-testid=home-greeting]").text()).toBe("Good morning, Ann");
      expect(wrapper.get("[data-testid=home-date]").text()).toBe("Tuesday 15 December");
    } finally {
      vi.useRealTimers();
    }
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

  it("coming back shows the last copy at once and swaps in the fresh one when it arrives (#166)", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.mocked(boardService.overview).mockResolvedValue([board({ open: 2 })]);
    mountView().unmount();
    await flushPromises();
    vi.setSystemTime(Date.now() + 6_000); // a while later: no longer fresh

    let fresh!: (b: BoardOverview[]) => void;
    vi.mocked(boardService.overview).mockReturnValue(new Promise((r) => (fresh = r)));
    const wrapper = mountView();
    await flushPromises();
    expect(wrapper.find("[data-testid=home-board-SOC]").exists()).toBe(true);
    expect(wrapper.get("[data-testid=home-board-counts]").text()).toContain("2 open");

    fresh([board({ open: 7 })]);
    await flushPromises();
    expect(wrapper.get("[data-testid=home-board-counts]").text()).toContain("7 open");
    vi.useRealTimers();
  });

  it("the sidebar's first board list doesn't load Home a second time; a board changed later does (#166)", async () => {
    vi.mocked(boardService.overview).mockResolvedValue([board({})]);
    vi.mocked(boardService.list).mockResolvedValue([{ id: "b1", name: "Social Media", prefix: "SOC", isArchived: false }]);
    mountView();
    await flushPromises();
    await useWorkspaceStore().loadBoards();
    await flushPromises();
    expect(boardService.overview).toHaveBeenCalledOnce();

    useWorkspaceStore().upsertBoard({ id: "b2", name: "Website", prefix: "WEB", isArchived: false });
    await flushPromises();
    expect(boardService.overview).toHaveBeenCalledTimes(2);
  });

  it("shows the error with a retry", async () => {
    let answer!: (b: BoardOverview[]) => void;
    vi.mocked(boardService.overview).mockRejectedValueOnce(new Error("down")).mockReturnValueOnce(new Promise((r) => (answer = r)));
    const wrapper = mountView();
    await flushPromises();
    expect(wrapper.find("[data-testid=home-board-SOC]").exists()).toBe(false);

    await wrapper.get("button").trigger("click");
    await flushPromises();
    // Try again shows that it is trying, not the same error (#166).
    expect(wrapper.find("[data-testid=loading-state]").exists()).toBe(true);
    answer([board({})]);
    await flushPromises();
    expect(wrapper.find("[data-testid=home-board-SOC]").exists()).toBe(true);
  });

  it("a failed refresh of My tasks keeps the count it had, not the boards' own (#166)", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.mocked(boardService.overview).mockResolvedValue([board({ mine: 1 })]);
    vi.mocked(myTasksService.get).mockResolvedValueOnce({ boards: [], tickets: [{}, {}, {}] as never }).mockRejectedValue(new Error("down"));
    const wrapper = mountView();
    await flushPromises();
    const tile = () => wrapper.get("[data-testid=home-glance-mine]").text();
    expect(tile()).toContain("3");

    vi.setSystemTime(Date.now() + 6_000);
    await queryClient.refetchQueries();
    await flushPromises();
    expect(tile()).toContain("3");
    vi.useRealTimers();
  });
});
