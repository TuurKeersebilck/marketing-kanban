import { api } from "./api";
import type { BoardRole } from "./users";

export type ColumnCategory = "Backlog" | "Unstarted" | "Started" | "Done";

/** Board-scope permissions (backend Permission enum). */
export type BoardPermission =
  | "BoardView"
  | "BoardManage"
  | "BoardManageMembers"
  | "BoardInvite"
  | "BoardArchive"
  | "TicketCreate"
  | "TicketEdit"
  | "TicketDelete";

export interface BoardSummary {
  id: string;
  name: string;
  prefix: string;
  isArchived: boolean;
}

export interface Column {
  id: string;
  name: string;
  category: ColumnCategory;
  position: string;
}

export interface Board extends BoardSummary {
  prefixLocked: boolean;
  columns: Column[];
  /** What the signed-in user may do here: for showing actions only, the server checks each one. */
  permissions: BoardPermission[];
}

export interface BoardMember {
  userId: string;
  displayName: string;
  email: string;
  role: BoardRole;
  isDisabled: boolean;
  addedAt: string;
}

/** Board settings → Members. Adding someone goes through inviteService.inviteToBoard. */
export const boardMemberService = {
  async list(boardId: string): Promise<BoardMember[]> {
    return (await api.get<BoardMember[]>(`/boards/${boardId}/members`)).data;
  },
  async changeRole(boardId: string, userId: string, role: BoardRole): Promise<BoardMember> {
    return (await api.put<BoardMember>(`/boards/${boardId}/members/${userId}`, { role })).data;
  },
  async remove(boardId: string, userId: string): Promise<void> {
    await api.delete(`/boards/${boardId}/members/${userId}`);
  },
};

export const boardService = {
  async list(): Promise<BoardSummary[]> {
    return (await api.get<BoardSummary[]>("/boards")).data;
  },
  async get(id: string): Promise<Board> {
    return (await api.get<Board>(`/boards/${id}`)).data;
  },
  async create(name: string, prefix: string): Promise<Board> {
    return (await api.post<Board>("/boards", { name, prefix })).data;
  },
  async update(id: string, name: string, prefix: string): Promise<Board> {
    return (await api.put<Board>(`/boards/${id}`, { name, prefix })).data;
  },
  async archive(id: string): Promise<Board> {
    return (await api.post<Board>(`/boards/${id}/archive`)).data;
  },
  async restore(id: string): Promise<Board> {
    return (await api.post<Board>(`/boards/${id}/restore`)).data;
  },
};

/** A prefix suggestion from a board name: initials of 2+ words, else the first letters (2 to 6, A to Z). */
export function suggestPrefix(name: string): string {
  const words = name
    .normalize("NFD")
    .replace(/[^A-Za-z\s]/g, "") // after NFD: accents are split off and dropped here
    .split(/\s+/)
    .filter(Boolean);
  const raw = words.length >= 2 ? words.map((w) => w[0]).join("") : (words[0] ?? "").slice(0, 3);
  return raw.toUpperCase().slice(0, 6);
}

export const isValidPrefix = (prefix: string) => /^[A-Z]{2,6}$/.test(prefix);
