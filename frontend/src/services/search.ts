import { api } from "./api";

/** One quick-jump result (#33): only tickets on boards the caller can see. */
export interface SearchResult {
  id: string;
  boardId: string;
  boardName: string;
  boardPrefix: string;
  key: string;
  title: string;
  columnName: string;
  isArchived: boolean;
  /** Text around the match when only the description or a comment matched. */
  snippet: string | null;
  /** The snippet is from a comment (#259). */
  inComment: boolean;
}

export const searchService = {
  async search(q: string, signal?: AbortSignal): Promise<SearchResult[]> {
    return (await api.get<SearchResult[]>("/search", { params: { q }, signal })).data;
  },
  /** Ids of the board's active tickets matching `q`, descriptions and comments included. */
  async boardTicketIds(boardId: string, q: string, signal?: AbortSignal): Promise<string[]> {
    return (await api.get<string[]>(`/boards/${boardId}/tickets/search`, { params: { q }, signal })).data;
  },
};

/** Where a result opens: archived tickets in the Archived tab, the rest on the board. */
export const resultPath = (r: SearchResult) =>
  r.isArchived ? `/b/${r.boardPrefix}/archived/${r.key}` : `/b/${r.boardPrefix}/${r.key}`;
