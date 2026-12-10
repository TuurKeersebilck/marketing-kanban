import { computed, ref, watch, type Ref } from "vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { boardService, type Board, type BoardPermission } from "@/services/boards";
import { toApiError, type ApiError } from "@/lib/apiError";

/**
 * The board behind a /b/:prefix route: the prefix is looked up in the sidebar's list (boards the
 * user can see), then the board is loaded by id. A prefix that isn't in the list is "not found",
 * exactly like a board the server refuses with 404.
 */
export function useBoard(prefix: Ref<string>) {
  const workspace = useWorkspaceStore();
  const board = ref<Board | null>(null);
  const loading = ref(true);
  const notFound = ref(false);
  const error = ref<ApiError | null>(null);

  async function load() {
    // A prefix change made here (router.replace after a save) already has the board: reloading would
    // overwrite whatever the user typed meanwhile.
    if (board.value && board.value.prefix === prefix.value.toUpperCase()) return;
    await reload();
  }

  /** Answers to an older request (the user moved to another board meanwhile) are dropped. */
  let latest = 0;

  async function reload() {
    const request = ++latest;
    const wanted = prefix.value.toUpperCase();
    if (board.value?.prefix !== wanted) board.value = null;
    loading.value = true;
    notFound.value = false;
    error.value = null;
    try {
      if (!workspace.boardsLoaded) await workspace.loadBoards();
      if (request !== latest) return;
      if (!workspace.boardsLoaded) {
        error.value = { code: "BOARDS_UNAVAILABLE", message: "Couldn't load your boards. Try again.", fieldErrors: {} };
        return;
      }
      const summary = workspace.boardByPrefix(wanted);
      if (!summary) {
        board.value = null;
        notFound.value = true;
        return;
      }
      const loaded = await boardService.get(summary.id);
      if (request !== latest) return;
      board.value = loaded;
    } catch (err) {
      if (request !== latest) return;
      const apiError = toApiError(err);
      if (apiError.status === 404) notFound.value = true;
      else error.value = apiError;
      board.value = null;
    } finally {
      if (request === latest) loading.value = false;
    }
  }

  watch(prefix, load, { immediate: true });

  /** Applies a server answer (rename, archive, restore) here and in the sidebar. */
  function apply(updated: Board) {
    board.value = updated;
    workspace.upsertBoard(updated);
  }

  const can = (permission: BoardPermission) => board.value?.permissions.includes(permission) ?? false;

  return { board, loading, notFound, error, load: reload, apply, can, title: computed(() => board.value?.name) };
}
