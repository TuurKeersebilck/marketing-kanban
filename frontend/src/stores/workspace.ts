import { defineStore } from "pinia";
import { computed, ref } from "vue";
import { workspaceService, type WorkspaceInfo } from "@/services/workspace";
import { boardService, type BoardSummary } from "@/services/boards";

export type { BoardSummary } from "@/services/boards";

/** Workspace branding (also before signing in) and the boards the user can see, for the sidebar. */
export const useWorkspaceStore = defineStore("workspace", () => {
  const name = ref("Marketing Kanban");
  const logoUrl = ref<string | null>(null);
  /** Whether people can sign in with Google too (#214). Null until the server has answered: the sign-in pages wait for it. */
  const googleSignIn = ref<boolean | null>(null);
  const infoFailed = ref(false);
  /** Whether there is a privacy notice, and terms (#239): their links only show then. */
  const hasPrivacyNotice = ref(false);
  const hasTerms = ref(false);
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
      googleSignIn.value = info.googleSignIn;
      setLegal(info.hasPrivacyNotice, info.hasTerms);
    } catch {
      infoFailed.value = true;
    }
  }

  function setInfo(info: WorkspaceInfo) {
    name.value = info.name;
    logoUrl.value = info.logoUrl;
  }

  function setLegal(privacyNotice: boolean, terms: boolean) {
    hasPrivacyNotice.value = privacyNotice;
    hasTerms.value = terms;
  }

  /** Counts changes made here (a new board, a rename), so an answer from before one never undoes it. */
  let changes = 0;

  /** Never throws: the sidebar shows what it has. False when the list couldn't be read. */
  async function loadBoards(): Promise<boolean> {
    boardsLoading.value = true;
    try {
      let before: number;
      let list: BoardSummary[];
      do {
        before = changes;
        list = await boardService.list();
      } while (before !== changes);
      allBoards.value = list;
      boardsLoaded.value = true;
      return true;
    } catch {
      return false; // the current list stays
    } finally {
      boardsLoading.value = false;
    }
  }

  /** Forget the boards: they belong to whoever was signed in. */
  function resetBoards() {
    changes++;
    allBoards.value = [];
    boardsLoaded.value = false;
  }

  /** After a create, rename, archive or restore: keeps the sidebar in step without a reload. */
  function upsertBoard(board: BoardSummary) {
    changes++;
    const summary = { id: board.id, name: board.name, prefix: board.prefix, isArchived: board.isArchived };
    const rest = allBoards.value.filter((b) => b.id !== board.id);
    allBoards.value = [...rest, summary].sort((a, b) => a.name.localeCompare(b.name) || a.prefix.localeCompare(b.prefix));
  }

  /** After a board was deleted for good (#172). */
  function removeBoard(id: string) {
    changes++;
    allBoards.value = allBoards.value.filter((b) => b.id !== id);
  }

  const boardByPrefix = (prefix: string) => allBoards.value.find((b) => b.prefix === prefix.toUpperCase());

  return {
    name, logoUrl, googleSignIn, infoFailed, hasPrivacyNotice, hasTerms, setLegal, allBoards, boards, archivedBoards, boardsLoading, boardsLoaded, removeBoard,
    loadInfo, setInfo, loadBoards, resetBoards, upsertBoard, boardByPrefix,
  };
});
