import { ref } from "vue";
import { toApiError } from "@/lib/apiError";
import { useAppToast } from "@/composables/useAppToast";
import { columnService, type Board, type Column, type ColumnCategory } from "@/services/boards";

/**
 * Column changes for one board, shared by Board settings → Columns and the board's own column menus
 * (#91), so both send the same calls with the same rules.
 *
 * One request at a time, in order: each answer is the whole board, so an older answer arriving last
 * would undo a newer one. Errors (LAST_DONE_COLUMN, COLUMN_HAS_TICKETS, ...) become a toast and the
 * action resolves to `undefined`. An action queued for a board that is no longer shown (the user went
 * to another board meanwhile) is dropped without a request.
 */
export function useColumnActions(board: () => Board | null, onChanged: (board: Board) => void) {
  const toast = useAppToast();
  const pending = ref(0);
  let queue: Promise<unknown> = Promise.resolve();

  /** `boardId` is the board at the click; the action reads the latest columns when it runs. */
  function run(action: (latest: Board) => Promise<Board>): Promise<Board | undefined> {
    const boardId = board()?.id;
    pending.value++;
    const result = queue.then(async () => {
      try {
        const latest = board();
        if (!latest || latest.id !== boardId) return undefined;
        const next = await action(latest);
        if (board()?.id === boardId) onChanged(next);
        return next;
      } catch (err) {
        toast.error(toApiError(err).message);
        return undefined;
      } finally {
        pending.value--;
      }
    });
    queue = result;
    return result;
  }

  /**
   * The column as the latest answer has it (queued actions run later than the click that made them),
   * or as clicked when it is gone: the server then answers COLUMN_NOT_FOUND, which the toast shows.
   */
  const latestOf = (b: Board, column: Column) => b.columns.find((c) => c.id === column.id) ?? column;

  return {
    pending,
    rename: (column: Column, name: string) =>
      run((b) => columnService.update(b.id, column.id, name, latestOf(b, column).category)),
    recategorise: (column: Column, category: ColumnCategory) =>
      run((b) => columnService.update(b.id, column.id, latestOf(b, column).name, category)),
    /** Puts the column right after `afterId` (null: first after the Backlog). */
    moveAfter: (columnId: string, afterId: string | null) => run((b) => columnService.move(b.id, columnId, afterId)),
    /** One place left or right, worked out when the request goes, from the latest order: earlier clicks may have moved things. */
    moveBy: (columnId: string, direction: -1 | 1) =>
      run(async (b) => {
        const list = b.columns.filter((c) => c.category !== "Backlog");
        const index = list.findIndex((c) => c.id === columnId);
        if (index < 0 || (direction === -1 && index === 0) || (direction === 1 && index === list.length - 1)) return b;
        const afterId = direction === -1 ? (list[index - 2]?.id ?? null) : list[index + 1]!.id;
        return columnService.move(b.id, columnId, afterId);
      }),
    remove: (columnId: string) => run((b) => columnService.remove(b.id, columnId)),
    add: (name: string, category: ColumnCategory) => run((b) => columnService.add(b.id, name, category)),
  };
}
