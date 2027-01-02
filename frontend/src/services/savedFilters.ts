import { queryOptions } from "@tanstack/vue-query";
import { api } from "./api";

/** Filters of a board under a name (#261): of the signed-in user, nobody else sees them. */
export interface SavedFilter {
  id: string;
  name: string;
  /** As in the address of the filtered board, see `filtersToText`. */
  query: string;
}

export const SAVED_FILTER_MAX_NAME = 50;

const url = (boardId: string, id?: string) => `/boards/${boardId}/saved-filters${id ? `/${id}` : ""}`;

export const savedFilterService = {
  list: async (boardId: string) => (await api.get<SavedFilter[]>(url(boardId))).data,
  create: async (boardId: string, name: string, query: string) => (await api.post<SavedFilter>(url(boardId), { name, query })).data,
  /** What is left out stays as it is. */
  update: async (boardId: string, id: string, change: { name?: string; query?: string }) => (await api.put<SavedFilter>(url(boardId, id), change)).data,
  remove: async (boardId: string, id: string) => {
    await api.delete(url(boardId, id));
  },
};

export const savedFiltersQuery = (boardId: string) =>
  queryOptions({ queryKey: ["saved-filters", boardId] as const, queryFn: () => savedFilterService.list(boardId) });
