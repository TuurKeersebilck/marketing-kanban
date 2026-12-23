import { defineStore } from "pinia";
import { computed, ref } from "vue";
import { workspaceService, type SignInMethod, type WorkspaceInfo } from "@/services/workspace";
import { boardService, type BoardSummary } from "@/services/boards";

export type { BoardSummary } from "@/services/boards";

/** Workspace branding (also before signing in) and the boards the user can see, for the sidebar. */
export const useWorkspaceStore = defineStore("workspace", () => {
  const name = ref("Marketing Kanban");
  const logoUrl = ref<string | null>(null);
  /** How people sign in here (#200). Null until the server has answered: the sign-in pages wait for it, not guess. */
  const signInMethod = ref<SignInMethod | null>(null);
  const infoFailed = ref(false);
  /** Every board the user can see, archived ones included. */
  const allBoards = ref<BoardSummary[]>([]);
  const boardsLoading = ref(false);
  const boardsLoaded = ref(false);

  const boards = computed(() => allBoards.value.filter((b) => !b.isArchived));
  const archivedBoards = computed(() => allBoards.value.filter((b) => b.isArchived));

  /** Never throws: on failure the default name stays; the sign-in pages offer to try again. */
  async function loadInfo() {
    infoFailed.value = false;
    try {
      const info = await workspaceService.info();
      setInfo(info);
      signInMethod.value = info.signInMethod;
    } catch {
      infoFailed.value = true;
    }
  }

  function setInfo(info: WorkspaceInfo) {
    name.value = info.name;
    logoUrl.value = info.logoUrl;
  }

  /** Never throws: the sidebar shows what it has. */
  async function loadBoards() {
    boardsLoading.value = true;
    try {
      allBoards.value = await boardService.list();
      boardsLoaded.value = true;
    } catch {
      // Keep the current list.
    } finally {
      boardsLoading.value = false;
    }
  }

  /** Forget the boards: they belong to whoever was signed in. */
  function resetBoards() {
    allBoards.value = [];
    boardsLoaded.value = false;
  }

  /** After a create, rename, archive or restore: keeps the sidebar in step without a reload. */
  function upsertBoard(board: BoardSummary) {
    const summary = { id: board.id, name: board.name, prefix: board.prefix, isArchived: board.isArchived };
    const rest = allBoards.value.filter((b) => b.id !== board.id);
    allBoards.value = [...rest, summary].sort((a, b) => a.name.localeCompare(b.name) || a.prefix.localeCompare(b.prefix));
  }

  /** After a board was deleted for good (#172). */
  function removeBoard(id: string) {
    allBoards.value = allBoards.value.filter((b) => b.id !== id);
  }

  const boardByPrefix = (prefix: string) => allBoards.value.find((b) => b.prefix === prefix.toUpperCase());

  return {
    name, logoUrl, signInMethod, infoFailed, allBoards, boards, archivedBoards, boardsLoading, boardsLoaded, removeBoard,
    loadInfo, setInfo, loadBoards, resetBoards, upsertBoard, boardByPrefix,
  };
});
