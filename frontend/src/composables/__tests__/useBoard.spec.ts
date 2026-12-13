import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { effectScope, nextTick, ref } from "vue";
import { useBoard } from "@/composables/useBoard";
import { useWorkspaceStore } from "@/stores/workspace";
import { useAuthStore } from "@/stores/auth";
import { boardService, type Board } from "@/services/boards";
import { authService } from "@/services/auth";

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
  id, name: id, prefix, isArchived: false, prefixLocked: false, columns: [], permissions: ["BoardView"],
});

function run(prefix: string) {
  const route = ref(prefix);
  const scope = effectScope();
  const state = scope.run(() => useBoard(route))!;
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

describe("workspace boards and the signed-in user", () => {
  it("are forgotten when another user signs in", async () => {
    setActivePinia(createPinia());
    const workspace = useWorkspaceStore();
    workspace.allBoards = summaries;
    workspace.boardsLoaded = true;
    vi.mocked(authService.login).mockResolvedValue({
      id: "2", email: "b@example.test", displayName: "B", workspaceRole: "Member", workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null,
    });

    await useAuthStore().login("b@example.test", "pw");
    await nextTick();

    expect(workspace.allBoards).toEqual([]);
    expect(workspace.boardsLoaded).toBe(false);
  });
});
