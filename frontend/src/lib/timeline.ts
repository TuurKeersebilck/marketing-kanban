import { describeActivity, type TicketActivity } from "@/lib/activity";
import type { Comment } from "@/services/comments";

export type TimelineEntry =
  | { kind: "comment"; key: string; comment: Comment }
  | { kind: "change"; key: string; activity: TicketActivity; text: string }
  /** Changes folded away: `count` of them, opened by `key`. */
  | { kind: "fold"; key: string; count: number };

/** A run of more changes than this in a row shows its first `SHOWN_OF_RUN` and folds the rest. */
export const FOLD_AFTER = 3;
export const SHOWN_OF_RUN = 2;

/**
 * Comments and changes in one list, newest first (both lists come newest first; changes of one edit
 * keep the server's order). Rows the timeline doesn't show (CommentAdded) are left out. A long run of
 * changes between comments folds, unless its key is in `expanded`.
 */
export function buildTimeline(comments: Comment[], activity: TicketActivity[], expanded: ReadonlySet<string> = new Set()): TimelineEntry[] {
  const changes = activity.flatMap((a) => {
    const text = describeActivity(a);
    return text === null ? [] : [{ kind: "change" as const, key: a.id, activity: a, text }];
  });
  const merged: (TimelineEntry & { kind: "comment" | "change" })[] = [];
  let c = 0;
  let a = 0;
  while (c < comments.length || a < changes.length) {
    const comment = comments[c];
    const change = changes[a];
    // Newest first; a comment wins a tie (it is what people come to read).
    // Compared as instants: the server writes a varying number of fraction digits, so strings don't sort.
    if (comment && (!change || Date.parse(comment.createdAt) >= Date.parse(change.activity.createdAt))) {
      merged.push({ kind: "comment", key: comment.id, comment });
      c++;
    } else if (change) {
      merged.push(change);
      a++;
    }
  }

  const result: TimelineEntry[] = [];
  let run: TimelineEntry[] = [];
  const flush = () => {
    if (run.length > FOLD_AFTER) {
      // Named by the run's oldest change: new changes join at the top, so an opened fold stays open.
      const foldKey = `fold-${run[run.length - 1]!.key}`;
      if (expanded.has(foldKey)) result.push(...run);
      else result.push(...run.slice(0, SHOWN_OF_RUN), { kind: "fold", key: foldKey, count: run.length - SHOWN_OF_RUN });
    } else {
      result.push(...run);
    }
    run = [];
  };
  for (const entry of merged) {
    if (entry.kind === "change") {
      run.push(entry);
    } else {
      flush();
      result.push(entry);
    }
  }
  flush();
  return result;
}
