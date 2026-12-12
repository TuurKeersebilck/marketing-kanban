/**
 * The ids directly above and below `id` in a column's tickets, in order: what a move sends to put a
 * ticket back in that spot later (the server anchors on whichever is still there). Both null when it
 * isn't in the list or is alone (a move then goes to the bottom).
 */
export function neighbours(column: readonly { id: string }[], id: string): { above: string | null; below: string | null } {
  const at = column.findIndex((t) => t.id === id);
  if (at < 0) return { above: null, below: null };
  return { above: column[at - 1]?.id ?? null, below: column[at + 1]?.id ?? null };
}
