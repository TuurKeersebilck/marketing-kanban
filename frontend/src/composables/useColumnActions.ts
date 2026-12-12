import { ref } from "vue";
import { toApiError } from "@/lib/apiError";
import { useAppToast } from "@/composables/useAppToast";
import { columnService, type Board, type ColumnCategory } from "@/services/boards";

/**
 * Column changes for one board, shared by Board settings → Columns and the board's own column menus
 * (#91), so both send the same calls with the same rules.
 *
 * One request at a time, in order: each answer is the whole board, so an older answer arriving last
 * would undo a newer one. Errors (LAST_DONE_COLUMN, COLUMN_NOT_EMPTY, ...) become a toast and the
 * action resolves to `undefined`.
 */
export function useColumnActions(board: () => Board, onChanged: (board: Board) => void) {
  const toast = useAppToast();
  const pending = ref(0);
  let queue: Promise<unknown> = Promise.resolve();

  function run(action: () => Promise<Board>): Promise<Board | undefined> {
    pending.value++;
    const result = queue.then(async () => {
      try {
        const next = await action();
        onChanged(next);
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

  /** The column as the latest answer has it: queued actions run later than the click that made them. */
  const current = (id: string) => board().columns.find((c) => c.id === id);
  /** The columns shown on the board, in order (the Backlog column is always first and fixed). */
  const boardColumns = () => board().columns.filter((c) => c.category !== "Backlog");

  return {
    pending,
    run,
    current,
    rename: (columnId: string, name: string) =>
      run(async () => {
        const latest = current(columnId);
        if (!latest) return board();
        return columnService.update(board().id, columnId, name, latest.category);
      }),
    recategorise: (columnId: string, category: ColumnCategory) =>
      run(async () => {
        const latest = current(columnId);
        if (!latest) return board();
        return columnService.update(board().id, columnId, latest.name, category);
      }),
    /** Puts the column right after `afterId` (null: first after the Backlog). */
    moveAfter: (columnId: string, afterId: string | null) => run(() => columnService.move(board().id, columnId, afterId)),
    /** One place left or right, worked out when the request goes, from the latest order: earlier clicks may have moved things. */
    moveBy: (columnId: string, direction: -1 | 1) =>
      run(async () => {
        const list = boardColumns();
        const index = list.findIndex((c) => c.id === columnId);
        if (index < 0 || (direction === -1 && index === 0) || (direction === 1 && index === list.length - 1)) return board();
        const afterId = direction === -1 ? (list[index - 2]?.id ?? null) : list[index + 1]!.id;
        return columnService.move(board().id, columnId, afterId);
      }),
    remove: (columnId: string) => run(() => columnService.remove(board().id, columnId)),
    add: (name: string, category: ColumnCategory) => run(() => columnService.add(board().id, name, category)),
  };
}
