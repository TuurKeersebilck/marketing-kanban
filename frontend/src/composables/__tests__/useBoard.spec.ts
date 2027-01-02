import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { effectScope, nextTick, ref } from "vue";
import { useBoard } from "@/composables/useBoard";
import { useWorkspaceStore } from "@/stores/workspace";
import { useAuthStore } from "@/stores/auth";
import { boardService, type Board } from "@/services/boards";
import { authService } from "@/services/auth";
import { forgetBoard, keepBoard, keptBoard } from "@/lib/keptBoard";

vi.mock("@/services/boards", async (orig) => ({
  ...(await orig<typeof import("@/services/boards")>()),
  boardService: { list: vi.fn(), get: vi.fn() },
}));
vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));

const summaries = [
  { id: "a", name: "Alpha", prefix: "AA", isArchived: false },
  { id: "b", name: "Beta", prefix: "BB", isArchived: false },
];
const full = (id: string, prefix: string): Board => ({
  id, name: id, subtitle: null, prefix, isArchived: false, prefixLocked: false, fields: [], columns: [], permissions: ["BoardView"],
});

function run(prefix: string, onOpen?: (id: string) => void) {
  const route = ref(prefix);
  const scope = effectScope();
  const state = scope.run(() => useBoard(route, onOpen))!;
  return { route, state, stop: () => scope.stop() };
}

describe("useBoard", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    setActivePinia(createPinia());
  });

  it("shows an error with retry, not 'not found', when the board list can't load", async () => {
    vi.mocked(boardService.list).mockRejectedValue(new Error("network"));
    const { state, stop } = run("AA");
    await flushPromises();

    expect(state.notFound.value).toBe(false);
    expect(state.error.value?.code).toBe("BOARDS_UNAVAILABLE");
    stop();
  });

  it("is 'not found' for a prefix the user can't see", async () => {
    vi.mocked(boardService.list).mockResolvedValue(summaries);
    const { state, stop } = run("HR");
    await flushPromises();

    expect(state.notFound.value).toBe(true);
    expect(boardService.get).not.toHaveBeenCalled();
    stop();
  });

  it("looks a board up again that isn't in the list: added to it, or renamed, since it was read (#219)", async () => {
    vi.mocked(boardService.list).mockResolvedValueOnce(summaries).mockResolvedValue([...summaries, { id: "n", name: "New", prefix: "NEW", isArchived: false }]);
    vi.mocked(boardService.get).mockResolvedValue(full("n", "NEW"));
    await useWorkspaceStore().loadBoards();
    const { state, stop } = run("NEW");
    await flushPromises();

    expect(state.board.value?.id).toBe("n");
    expect(state.notFound.value).toBe(false);
    expect(boardService.list).toHaveBeenCalledTimes(2);
    stop();
  });

  it("doesn't ask for the list again for a board that is in it, nor twice in a row", async () => {
    vi.mocked(boardService.list).mockResolvedValue(summaries);
    vi.mocked(boardService.get).mockResolvedValue(full("a", "AA"));
    await useWorkspaceStore().loadBoards();
    const known = run("AA");
    await flushPromises();
    expect(boardService.list).toHaveBeenCalledTimes(1);
    known.stop();

    const unknown = run("HR");
    await flushPromises();
    expect(boardService.list).toHaveBeenCalledTimes(2);
    expect(unknown.state.notFound.value).toBe(true);
    unknown.stop();
  });

  it("says it couldn't look, not 'not found', when that second look fails", async () => {
    vi.mocked(boardService.list).mockResolvedValueOnce(summaries).mockRejectedValue(new Error("network"));
    await useWorkspaceStore().loadBoards();
    const { state, stop } = run("NEW");
    await flushPromises();

    expect(state.notFound.value).toBe(false);
    expect(state.error.value?.code).toBe("BOARDS_UNAVAILABLE");
    stop();
  });

  it("asks once for a board the list has but the server refuses, never without end", async () => {
    vi.mocked(boardService.list).mockResolvedValue(summaries);
    // The limit keeps a loop from filling the memory: past it the answer never comes.
    vi.mocked(boardService.get).mockImplementation(() =>
      vi.mocked(boardService.get).mock.calls.length > 5 ? new Promise(() => {}) : Promise.reject({ isAxiosError: true, response: { status: 404, data: { code: "BOARD_NOT_FOUND", message: "Board not found." } } }),
    );
    const { state, stop } = run("AA");
    for (let i = 0; i < 20; i++) await flushPromises();

    expect(boardService.get).toHaveBeenCalledTimes(1);
    expect(state.notFound.value).toBe(true);
    stop();
  });

  it("opens the board as soon as the list has it, while 'not found' is on screen", async () => {
    vi.mocked(boardService.list).mockResolvedValue(summaries);
    vi.mocked(boardService.get).mockResolvedValue(full("n", "NEW"));
    const { state, stop } = run("NEW");
    await flushPromises();
    expect(state.notFound.value).toBe(true);

    vi.mocked(boardService.list).mockResolvedValue([...summaries, { id: "n", name: "New", prefix: "NEW", isArchived: false }]);
    await useWorkspaceStore().loadBoards();
    await flushPromises();
    expect(state.board.value?.id).toBe("n");
    stop();
  });

  describe("a board shown before (#181)", () => {
    const kept = (board: Board) => keepBoard({ board, tickets: [], labels: [], assignable: [] });
    beforeEach(() => {
      vi.mocked(boardService.list).mockResolvedValue(summaries);
      forgetBoard("a");
    });

    it("shows at once and is then replaced by the fresh one; its id is known before that answer", async () => {
      kept({ ...full("a", "AA"), name: "Old" });
      let answer!: (b: Board) => void;
      vi.mocked(boardService.get).mockReturnValue(new Promise((r) => (answer = r)));
      const onOpen = vi.fn();
      const { state, stop } = run("AA", onOpen);
      await flushPromises();

      expect(onOpen).toHaveBeenCalledExactlyOnceWith("a");
      expect(state.board.value?.name).toBe("Old");
      answer({ ...full("a", "AA"), name: "New" });
      await flushPromises();
      expect(state.board.value?.name).toBe("New");
      stop();
    });

    it("is not used without onOpen: Board settings' forms must not start from old values", async () => {
      kept(full("a", "AA"));
      vi.mocked(boardService.get).mockReturnValue(new Promise(() => {}));
      const { state, stop } = run("AA");
      await flushPromises();

      expect(state.board.value).toBeNull();
      stop();
    });

    it("keeps a change made while the fresh one was still loading", async () => {
      kept(full("a", "AA"));
      let answer!: (b: Board) => void;
      vi.mocked(boardService.get).mockReturnValue(new Promise((r) => (answer = r)));
      const { state, stop } = run("AA", vi.fn());
      await flushPromises();

      state.apply({ ...full("a", "AA"), name: "Renamed" });
      answer(full("a", "AA"));
      await flushPromises();
      expect(state.board.value?.name).toBe("Renamed");
      expect(state.loading.value).toBe(false);
      stop();
    });

    it("stays on screen, with the error, when only the refresh fails", async () => {
      kept(full("a", "AA"));
      vi.mocked(boardService.get).mockRejectedValue(new Error("network"));
      const { state, stop } = run("AA", vi.fn());
      await flushPromises();

      expect(state.board.value?.id).toBe("a");
      expect(state.error.value).not.toBeNull();
      expect(state.loading.value).toBe(false);
      stop();
    });

    it("is not used when its prefix changed meanwhile: its links would be dead", async () => {
      kept(full("a", "OLD"));
      vi.mocked(boardService.get).mockReturnValue(new Promise(() => {}));
      const { state, stop } = run("AA", vi.fn());
      await flushPromises();

      expect(state.board.value).toBeNull();
      expect(keptBoard("a")).toBeUndefined();
      stop();
    });

    it("goes away, also from memory, when the user can no longer see it", async () => {
      kept(full("a", "AA"));
      vi.mocked(boardService.get).mockRejectedValue({ isAxiosError: true, response: { status: 404, data: { code: "BOARD_NOT_FOUND", message: "Board not found." } } });
      const { state, stop } = run("AA", vi.fn());
      await flushPromises();

      expect(state.board.value).toBeNull();
      expect(state.notFound.value).toBe(true);
      expect(keptBoard("a")).toBeUndefined();
      stop();
    });
  });

  it("ignores a slower answer for the board the user already left", async () => {
    vi.mocked(boardService.list).mockResolvedValue(summaries);
    let resolveA!: (b: Board) => void;
    vi.mocked(boardService.get)
      .mockReturnValueOnce(new Promise((r) => (resolveA = r)))
      .mockResolvedValueOnce(full("b", "BB"));
    const { route, state, stop } = run("AA");
    await flushPromises();

    route.value = "BB";
    await flushPromises();
    resolveA(full("a", "AA")); // A answers last
    await flushPromises();

    expect(state.board.value?.id).toBe("b");
    expect(state.loading.value).toBe(false);
    stop();
  });

  it("doesn't show the previous board while another one loads", async () => {
    vi.mocked(boardService.list).mockResolvedValue(summaries);
    vi.mocked(boardService.get).mockResolvedValueOnce(full("a", "AA")).mockReturnValueOnce(new Promise(() => {}));
    const { route, state, stop } = run("AA");
    await flushPromises();

    route.value = "BB";
    await nextTick();

    expect(state.board.value).toBeNull();
    stop();
  });
});

describe("the list of boards", () => {
  it("never loses a board made here while an older answer was on its way (#219)", async () => {
    vi.resetAllMocks();
    setActivePinia(createPinia());
    const workspace = useWorkspaceStore();
    const made = { id: "n", name: "New", prefix: "NEW", isArchived: false };
    let answer!: (list: typeof summaries) => void;
    vi.mocked(boardService.list).mockReturnValueOnce(new Promise((r) => (answer = r))).mockResolvedValue([...summaries, made]);
    const loading = workspace.loadBoards();
    workspace.upsertBoard(made);
    answer(summaries);
    expect(await loading).toBe(true);
    expect(workspace.boardByPrefix("NEW")).toEqual(made);
  });
});

describe("workspace boards and the signed-in user", () => {
  it("are forgotten when another user signs in", async () => {
    setActivePinia(createPinia());
    const workspace = useWorkspaceStore();
    workspace.allBoards = summaries;
    workspace.boardsLoaded = true;
    vi.mocked(authService.login).mockResolvedValue({
      id: "2", email: "b@example.test", displayName: "B", workspaceRole: "Member", workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true,
    });

    await useAuthStore().login("b@example.test", "pw");
    await nextTick();

    expect(workspace.allBoards).toEqual([]);
    expect(workspace.boardsLoaded).toBe(false);
  });
});
