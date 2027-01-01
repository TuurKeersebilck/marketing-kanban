import type { TrelloCounts, TrelloNotes } from "@/services/imports";

export const plural = (count: number, one: string, many = `${one}s`) => `${count.toLocaleString("en")} ${count === 1 ? one : many}`;

/** "12 tickets, 3 archived tickets, 40 comments and 6 labels" */
export function describeCounts(counts: TrelloCounts): string {
  const parts = [
    plural(counts.tickets, "ticket"),
    ...(counts.archived ? [plural(counts.archived, "archived ticket")] : []),
    plural(counts.comments, "comment"),
    plural(counts.labels, "label"),
  ];
  return `${parts.slice(0, -1).join(", ")} and ${parts.at(-1)}`;
}

/** What someone has to know about an import: the same words before and after it. */
export function describeNotes(notes: TrelloNotes, shortenedTexts = 0): string[] {
  const lines: [unknown, string][] = [
    [notes.files, `${plural(notes.files, "file")}: Trello doesn't export files themselves. Their names are in the descriptions.`],
    [notes.olderCommentsMissing, "Older comments can be missing: Trello only exports the 1,000 latest changes of a board, comments included."],
    [notes.fromArchivedLists, `${plural(notes.fromArchivedLists, "card")} from archived lists: in the archive.`],
    [notes.dueDatesDone, `${plural(notes.dueDatesDone, "card")} ticked as complete in a list that isn't Done: without the due date, which would show as overdue.`],
    [notes.withCustomFields, `${plural(notes.withCustomFields, "card")} with custom fields: without what is in those fields.`],
    [notes.templates, `${plural(notes.templates, "template card")}: left out.`],
    [notes.labelsLeftOut, `${plural(notes.labelsLeftOut, "label")}: left out, the least used ones. A board can have 100.`],
    [notes.shortenedTitles, `${plural(notes.shortenedTitles, "long title")}: shortened. The whole title is in the description.`],
    [shortenedTexts, `${plural(shortenedTexts, "description or comment", "descriptions and comments")}: too long, so the end or the formatting is missing.`],
  ];
  return lines.filter(([applies]) => applies).map(([, text]) => text);
}
