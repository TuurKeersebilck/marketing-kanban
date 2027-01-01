import { ref, type Ref } from "vue";
import { useAppToast } from "@/composables/useAppToast";
import { formatDueDate } from "@/lib/dueDates";
import { toApiError } from "@/lib/apiError";
import { neighbours } from "@/lib/neighbours";
import { ticketService, type BulkChange, type BulkResult, type MovedFrom, type Ticket } from "@/services/tickets";

/** "MKT-012" for one, "3 tickets" for more. */
const which = (tickets: Ticket[]) => (tickets.length === 1 ? tickets[0]!.key : `${tickets.length} tickets`);

/** What it did. `name`: of the column, person or label it is about. */
export function doneMessage(change: BulkChange, tickets: Ticket[], name: string): string {
  const these = which(tickets);
  switch (change.action) {
    case "Move": return `${these} moved to ${name}`;
    case "Assign": return `${name} assigned to ${these}`;
    case "Unassign": return `${name} unassigned from ${these}`;
    case "AddLabel": return `${name} added to ${these}`;
    case "RemoveLabel": return `${name} removed from ${these}`;
    case "SetPriority": return change.priority ? `Priority of ${these} set to ${change.priority}` : `Priority removed from ${these}`;
    case "SetDueDate": return change.dueDate ? `Due date of ${these} set to ${formatDueDate(change.dueDate)}` : `Due date removed from ${these}`;
    case "Archive": return `${these} archived`;
    case "Restore": return `${these} restored`;
  }
}

/** Some were archived or deleted by someone else between ticking them and this. */
const skippedMessage = (n: number) => (n ? `${n} skipped: archived or deleted in the meantime.` : undefined);

/**
 * One change to all ticked tickets (#257), one at a time. Undo for the two that take tickets out of sight or out of their
 * place: a move and archiving.
 */
export function useBulkActions({ boardId, tickets, changed, reload }: {
  boardId: Ref<string | undefined>;
  /** Everything on the board in board order, for the places a move takes them from. */
  tickets: Ref<Ticket[]>;
  changed: (tickets: Ticket[]) => void;
  reload: () => void;
}) {
  const toast = useAppToast();
  const busy = ref(false);

  function applyTo(id: string, result: BulkResult) {
    if (boardId.value !== id) return;
    if (result.changed.length) changed(result.changed);
    if (result.skipped) reload(); // this page didn't know yet
  }

  /** The neighbours each has now: also ones that move along, those are put back first. */
  function placesOf(chosen: Ticket[]): MovedFrom[] {
    return chosen.map((t) => {
      const { above, below } = neighbours(tickets.value.filter((other) => other.columnId === t.columnId), t.id);
      return { ticketId: t.id, columnId: t.columnId, beforeId: above, afterId: below };
    });
  }

  async function run(change: BulkChange, name: string, chosen: Ticket[]) {
    const id = boardId.value;
    if (!id || busy.value || !chosen.length) return;
    busy.value = true;
    const places = change.action === "Move" ? placesOf(chosen) : [];
    try {
      const result = await ticketService.changeMany(id, chosen.map((t) => t.id), change);
      applyTo(id, result);
      const skipped = skippedMessage(result.skipped);
      if (!result.changed.length) {
        toast.info(result.unchanged ? "Nothing to change: they are like that already." : "Nothing changed.", skipped);
        return;
      }
      const message = doneMessage(change, result.changed, name);
      const ids = new Set(result.changed.map((t) => t.id));
      if (change.action === "Move")
        toast.successWithUndo(message, () => void undo(id, "Move", () => ticketService.moveManyBack(id, change.columnId, places.filter((p) => ids.has(p.ticketId)))), skipped);
      else if (change.action === "Archive")
        toast.successWithUndo(message, () => void undo(id, "Archive", () => ticketService.changeMany(id, [...ids], { action: "Restore" })), skipped);
      else toast.success(message, skipped);
    } catch (err) {
      failed(id, err);
    } finally {
      busy.value = false;
    }
  }

  async function undo(id: string, what: "Move" | "Archive", send: () => Promise<BulkResult>) {
    try {
      const result = await send();
      applyTo(id, result);
      const n = result.changed.length;
      const stayed = result.skipped ? `${result.skipped} not put back: moved, archived or deleted in the meantime.` : undefined;
      if (n) toast.success(`${what} undone: ${which(result.changed)} ${n === 1 ? "is" : "are"} back`, stayed);
      else toast.info("Nothing to undo", stayed ?? "They are back already.");
    } catch (err) {
      failed(id, err);
    }
  }

  function failed(id: string, err: unknown) {
    const error = toApiError(err);
    toast.error(error.message);
    if (boardId.value === id && (error.status === 409 || error.status === 404)) reload();
  }

  return { busy, run };
}
