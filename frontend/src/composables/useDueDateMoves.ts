import { ref } from "vue";
import { useAppToast } from "./useAppToast";
import { toApiError } from "@/lib/apiError";
import { formatDay } from "@/lib/calendarDays";
import { ticketService, type Ticket } from "@/services/tickets";

/**
 * A ticket dropped on another day of the calendar (#256). It shows there at once; the server's answer then takes over, or the
 * ticket goes back. Each request says which day the ticket came from, so neither a drag nor its Undo overwrites a date that
 * someone else chose meanwhile.
 *
 * `changed` gets the ticket as the server has it now; `reload` runs when this page turned out to be out of date.
 */
export function useDueDateMoves(page: { changed: (ticket: Ticket) => void; reload: () => void }) {
  const toast = useAppToast();
  /** The day each ticket was dropped on, by its id, until the server has answered. */
  const moving = ref(new Map<string, string>());

  /** The same tickets, with those being moved on their new day. */
  const withMoves = (tickets: Ticket[]) =>
    moving.value.size ? tickets.map((t) => (moving.value.has(t.id) ? { ...t, dueDate: moving.value.get(t.id)! } : t)) : tickets;

  async function save(ticket: Ticket, from: string, to: string, done: (saved: Ticket) => void) {
    if (moving.value.has(ticket.id)) return;
    moving.value.set(ticket.id, to);
    try {
      const saved = await ticketService.moveDueDate(ticket.boardId, ticket.id, from, to);
      page.changed(saved);
      done(saved);
    } catch (err) {
      const error = toApiError(err);
      toast.error(error.message);
      if (error.status === 409 || error.status === 404) page.reload();
    } finally {
      moving.value.delete(ticket.id);
    }
  }

  const move = (ticket: Ticket, from: string, to: string) =>
    save(ticket, from, to, (moved) =>
      toast.successWithUndo(`${moved.key} moved to ${formatDay(to)}`, () =>
        void save(moved, to, from, (back) => toast.success(`${back.key} is back on ${formatDay(from)}`))));

  return { moving, withMoves, move };
}
