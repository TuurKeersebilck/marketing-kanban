import { api } from "./api";
import { ATTACHMENT_MAX_BYTES } from "./attachments";
import type { Board, ColumnCategory } from "./boards";

/** Like the server, and like any other file here. */
export const IMPORT_MAX_BYTES = ATTACHMENT_MAX_BYTES;

export interface TrelloList {
  id: string;
  name: string;
  cards: number;
  /** From the list's name; whoever imports decides. */
  suggested: ColumnCategory;
  /** Cards here with a due date that is ticked as complete: in `notes.dueDatesDone`, unless this is a Done list. */
  dueDatesDone: number;
}

/** Someone on a card or behind a comment. An export has no email addresses. */
export interface TrelloMember {
  id: string;
  name: string;
  cards: number;
  comments: number;
}

/** What comes along differently, or not at all. */
export interface TrelloNotes {
  fromArchivedLists: number;
  templates: number;
  shortenedTitles: number;
  labelsLeftOut: number;
  files: number;
  withCustomFields: number;
  dueDatesDone: number;
  olderCommentsMissing: boolean;
}

export interface TrelloCounts {
  tickets: number;
  archived: number;
  comments: number;
  labels: number;
}

export interface TrelloPreview extends TrelloCounts {
  name: string;
  lists: TrelloList[];
  members: TrelloMember[];
  notes: TrelloNotes;
}

export interface TrelloImport extends TrelloCounts {
  board: Board;
  shortenedTexts: number;
  notes: TrelloNotes;
}

export interface TrelloOptions {
  name: string;
  prefix: string;
  columns: { listId: string; category: ColumnCategory }[];
  members: { memberId: string; userId: string }[];
}

// The shared instance defaults to JSON, which would make axios serialize the form as JSON.
const asForm = { headers: { "Content-Type": "multipart/form-data" } };

/** A new board from a Trello export (#255). The server keeps nothing in between: both get the file. */
export const importService = {
  async previewTrello(file: File): Promise<TrelloPreview> {
    const form = new FormData();
    form.append("file", file);
    return (await api.post<TrelloPreview>("/boards/import/trello/preview", form, asForm)).data;
  },
  async trello(file: File, options: TrelloOptions): Promise<TrelloImport> {
    const form = new FormData();
    form.append("file", file);
    form.append("options", JSON.stringify(options));
    return (await api.post<TrelloImport>("/boards/import/trello", form, asForm)).data;
  },
};
