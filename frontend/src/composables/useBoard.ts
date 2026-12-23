import { computed, ref, watch, type Ref } from "vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { boardService, type Board, type BoardPermission } from "@/services/boards";
import { toApiError, type ApiError } from "@/lib/apiError";
import { forgetBoard, keptBoard } from "@/lib/keptBoard";

/**
 * The board behind a /b/:prefix route: the prefix is looked up in the sidebar's list (boards the
 * user can see), then the board is loaded by id. A prefix that isn't in the list is looked up once more in a
 * fresh one (#219: added to the board, or a new prefix, since the list was read). Still not there is "not
 * found", exactly like a board the server refuses with 404.
 *
 * With `onOpen` (the board page, #181) a board shown before appears at once, as it was, while it loads again;
 * `onOpen` gets its id as soon as that is known, to start the page's other requests at the same time. Not for
 * Board settings: its forms would start from old values.
 */
export function useBoard(prefix: Ref<string>, onOpen?: (boardId: string) => void) {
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
      let read = workspace.boardsLoaded;
      if (!read || !workspace.boardByPrefix(wanted)) read = await workspace.loadBoards();
      if (request !== latest) return;
      if (!read) {
        error.value = { code: "BOARDS_UNAVAILABLE", message: "Couldn't load your boards. Try again.", fieldErrors: {} };
        return;
      }
      const summary = workspace.boardByPrefix(wanted);
      if (!summary) {
        board.value = null;
        notFound.value = true;
        return;
      }
      if (onOpen && board.value?.id !== summary.id) {
        onOpen(summary.id);
        const kept = keptBoard(summary.id)?.board;
        // Renamed meanwhile: its tickets' keys, and so their links, have the old prefix.
        if (kept && kept.prefix !== summary.prefix) forgetBoard(summary.id);
        board.value = kept?.prefix === summary.prefix ? kept : null;
      }
      const loaded = await boardService.get(summary.id);
      if (request !== latest) return;
      board.value = loaded;
    } catch (err) {
      if (request !== latest) return;
      const apiError = toApiError(err);
      const gone = apiError.status === 404 || apiError.status === 403;
      // A board already on screen stays there when only its refresh failed; the page shows the error above it.
      if (board.value && !gone) {
        error.value = apiError;
        return;
      }
      if (board.value) forgetBoard(board.value.id);
      if (apiError.status === 404) notFound.value = true;
      else error.value = apiError;
      board.value = null;
    } finally {
      if (request === latest) loading.value = false;
    }
  }

  watch(prefix, load, { immediate: true });
  // "Not found" is on screen and the sidebar's list, read again, has it now. Only the moment it appears there counts:
  // a board the list has and the server refuses would otherwise be asked for again without end.
  watch(
    () => workspace.boardByPrefix(prefix.value) !== undefined,
    (listed) => {
      if (listed && notFound.value && !loading.value) void reload();
    },
  );

  /** Applies a server answer (rename, archive, restore) here and in the sidebar. */
  function apply(updated: Board) {
    if (board.value?.id === updated.id) {
      latest++; // a request still running is from before this change
      loading.value = false;
    }
    board.value = updated;
    workspace.upsertBoard(updated);
  }

  const can = (permission: BoardPermission) => board.value?.permissions.includes(permission) ?? false;

  return { board, loading, notFound, error, load: reload, apply, can, title: computed(() => board.value?.name) };
}
