import { onScopeDispose, watch, type Ref } from "vue";
import { watchBoard, type BoardListener } from "@/services/live";

/**
 * Follows the board with this id live while the component lives (#35): joins when the id is set,
 * switches when it changes, leaves on unmount.
 */
export function useLiveBoard(boardId: Ref<string | undefined>, listener: BoardListener) {
  let stop: (() => void) | undefined;
  watch(
    boardId,
    (id) => {
      stop?.();
      stop = id ? watchBoard(id, listener) : undefined;
    },
    { immediate: true },
  );
  onScopeDispose(() => stop?.());
}

/** Whether a card from a live update may replace the one shown: never an older state over a newer one. */
export function isNotOlder(incoming: { updatedAt: string }, shown: { updatedAt: string } | undefined) {
  return !shown || Date.parse(incoming.updatedAt) >= Date.parse(shown.updatedAt);
}
