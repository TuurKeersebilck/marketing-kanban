import { ref } from "vue";
import { useAppToast } from "./useAppToast";
import { toApiError } from "@/lib/apiError";
import { formatDay } from "@/lib/calendarDays";
import { queryClient } from "@/lib/queryClient";
import { boardOverviewQuery } from "@/services/boards";
import { CALENDAR_KEY, type CalendarTickets } from "@/services/calendar";
import { myTasksQuery } from "@/services/myTasks";
import { ticketService, type Ticket } from "@/services/tickets";

/** The message with Undo of each ticket's last move, whichever calendar showed it. */
const undoable = new Map<string, string | number>();

/**
 * A ticket dropped on another day of the calendar (#256). It shows there at once; the server's answer then takes over, or the
 * ticket goes back. Each request says which day the ticket came from, so neither a drag nor its Undo overwrites a date that
 * someone else chose meanwhile.
 *
 * `changed` gets the ticket as the server has it now; `reload` runs when this page turned out to be out of date. The calendar
 * of all boards, My tasks and Home are always kept right here, whoever asks: Undo may be clicked there for a move made on a
 * board's calendar. `hides`: whether the page's filters leave out a ticket, which then would just vanish.
 */
export function useDueDateMoves(page?: { changed: (ticket: Ticket) => void; reload: () => void; hides?: (ticket: Ticket) => boolean }) {
  const toast = useAppToast();
  /** The day each ticket was dropped on, by its id, until the server has answered. */
  const moving = ref(new Map<string, string>());

  /** The same tickets, with those being moved on their new day. */
  const withMoves = (tickets: Ticket[]) =>
    moving.value.size ? tickets.map((t) => (moving.value.has(t.id) ? { ...t, dueDate: moving.value.get(t.id)! } : t)) : tickets;

  const readAgain = () => {
    for (const queryKey of [[CALENDAR_KEY], myTasksQuery.queryKey, boardOverviewQuery.queryKey]) void queryClient.invalidateQueries({ queryKey });
  };

  async function save(ticket: Ticket, from: string, to: string, done: (saved: Ticket) => void) {
    if (moving.value.has(ticket.id)) return;
    moving.value.set(ticket.id, to);
    // Moving it once more: the Undo of the move before would go back from a day it no longer is on.
    if (undoable.has(ticket.id)) toast.dismiss(undoable.get(ticket.id)!);
    undoable.delete(ticket.id);
    try {
      const saved = await ticketService.moveDueDate(ticket.boardId, ticket.id, from, to);
      // A month still loading may be from before the move, and asking again would wait for that answer: stop it first.
      await queryClient.cancelQueries({ queryKey: [CALENDAR_KEY] });
      queryClient.setQueriesData<CalendarTickets>({ queryKey: [CALENDAR_KEY] }, (old) => old && { ...old, tickets: old.tickets.map((t) => (t.id === saved.id ? saved : t)) });
      readAgain();
      page?.changed(saved);
      done(saved);
    } catch (err) {
      const error = toApiError(err);
      toast.error(error.message);
      // 403: no longer allowed to edit here. Without reading again the other tickets would still seem to move.
      if (error.status === 409 || error.status === 404 || error.status === 403) {
        readAgain();
        page?.reload();
      }
    } finally {
      moving.value.delete(ticket.id);
    }
  }

  const move = (ticket: Ticket, from: string, to: string) =>
    save(ticket, from, to, (moved) => {
      const undo = () => void save(moved, to, from, (back) => toast.success(`${back.key} is back on ${formatDay(from)}`));
      const hidden = page?.hides?.(moved) ? ". Your filters hide it." : "";
      undoable.set(moved.id, toast.successWithUndo(`${moved.key} moved to ${formatDay(to)}${hidden}`, undo));
    });

  return { moving, withMoves, move };
}
