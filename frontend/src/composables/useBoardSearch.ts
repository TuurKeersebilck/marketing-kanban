import { ref, watch, type Ref } from "vue";
import { searchService } from "@/services/search";

/**
 * The server's matches for a board's search text (descriptions and comments included, #33, #259): null while there
 * is none yet. `revision` changes with the tickets (an edit, a comment, a new or restored ticket), so the answer is asked
 * again then; the old answer stays until the new one comes, so the board doesn't flicker. Only the
 * latest question counts.
 */
export function useBoardSearch(boardId: Ref<string | undefined>, q: Ref<string>, revision: Ref<string>) {
  const ids = ref<Set<string> | null>(null);
  let controller: AbortController | undefined;
  let lastAsked = "";

  watch(
    () => [boardId.value, q.value, revision.value] as const,
    async ([board, text]) => {
      controller?.abort();
      controller = undefined; // an answer still on its way no longer counts, even when nothing new is asked
      const question = `${board}\u0000${text}`;
      if (question !== lastAsked) ids.value = null; // other text or board: the old answer is no answer
      lastAsked = question;
      if (!board || !text) return;
      const mine = (controller = new AbortController());
      try {
        const found = await searchService.boardTicketIds(board, text, mine.signal);
        if (controller === mine) ids.value = new Set(found);
      } catch {
        // Title and key still match; a failed search only finds less.
      }
    },
    { immediate: true },
  );
  return ids;
}
