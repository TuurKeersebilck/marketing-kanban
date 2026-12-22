import { queryClient } from "@/lib/queryClient";
import type { Board } from "@/services/boards";
import type { Label } from "@/services/labels";
import type { Ticket, UserRef } from "@/services/tickets";

/**
 * A board as it was last shown (#181), so opening it again shows it at once while a fresh copy loads, like
 * Home and My tasks. It lives in the query client, for as long as this tab is open: emptied when the
 * signed-in user changes, forgotten when access to the board is lost. The page writes it itself instead of using a query, because its
 * tickets also change by drags and live updates, with their own rules for which answer wins (#147).
 */
export interface KeptBoard {
  board: Board;
  tickets: Ticket[];
  labels: Label[];
  assignable: UserRef[];
}

const ROOT = "kept-board";
queryClient.setQueryDefaults([ROOT], { gcTime: Infinity });

export const keptBoard = (id: string) => queryClient.getQueryData<KeptBoard>([ROOT, id]);
export const keepBoard = (kept: KeptBoard) => void queryClient.setQueryData([ROOT, kept.board.id], kept);
export const forgetBoard = (id: string) => queryClient.removeQueries({ queryKey: [ROOT, id] });
