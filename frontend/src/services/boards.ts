import { api } from "./api";
import type { BoardRole } from "./users";

export type ColumnCategory = "Backlog" | "Unstarted" | "Started" | "Done";

/** Board-scope permissions (backend Permission enum). */
export type BoardPermission =
  | "BoardView"
  | "BoardManage"
  | "BoardChangePrefix"
  | "BoardManageMembers"
  | "BoardInvite"
  | "BoardArchive"
  /** Only on an archived board, Workspace Admins only (#172). */
  | "BoardDelete"
  | "TicketCreate"
  | "TicketEdit"
  | "TicketDelete"
  | "TicketComment"
  | "CommentDeleteAny"
  | "TicketWatch"
  | "RecurringManage"
  | "LabelCreate";

export interface BoardSummary {
  id: string;
  name: string;
  prefix: string;
  isArchived: boolean;
}

/** Home (#86): a live board with ticket counts. Mine and overdue count only tickets on the board (not the Backlog). */
export interface BoardOverview {
  id: string;
  name: string;
  prefix: string;
  backlog: number;
  open: number;
  done: number;
  mine: number;
  overdue: number;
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
  /** The ticket panel's properties in this board's order, hidden ones included (#196). */
  fields: BoardField[];
  /** What the signed-in user may do here: for showing actions only, the server checks each one. */
  permissions: BoardPermission[];
}

/** A property of the ticket panel (lib/ticketFields). */
export interface BoardField {
  key: string;
  isHidden: boolean;
}

export interface BoardMember {
  userId: string;
  displayName: string;
  email: string;
  role: BoardRole;
  isDisabled: boolean;
  addedAt: string;
  /** The profile picture (#139), null for initials. */
  avatarUrl: string | null;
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

/** Board settings → Columns. Every call returns the whole board with its columns in order. */
export const columnService = {
  async add(boardId: string, name: string, category: ColumnCategory): Promise<Board> {
    return (await api.post<Board>(`/boards/${boardId}/columns`, { name, category })).data;
  },
  async update(boardId: string, columnId: string, name: string, category: ColumnCategory): Promise<Board> {
    return (await api.put<Board>(`/boards/${boardId}/columns/${columnId}`, { name, category })).data;
  },
  /** Puts the column right after `afterId`; null puts it first (after the Backlog column). */
  async move(boardId: string, columnId: string, afterId: string | null): Promise<Board> {
    return (await api.post<Board>(`/boards/${boardId}/columns/${columnId}/move`, { afterId })).data;
  },
  async remove(boardId: string, columnId: string): Promise<Board> {
    return (await api.delete<Board>(`/boards/${boardId}/columns/${columnId}`)).data;
  },
};

/** The server's limit on a column name. */
export const COLUMN_MAX_NAME = 50;

export const COLUMN_CATEGORY_LABELS: Record<Exclude<ColumnCategory, "Backlog">, string> = {
  Unstarted: "To do",
  Started: "In progress",
  Done: "Done",
};

export const boardService = {
  async list(): Promise<BoardSummary[]> {
    return (await api.get<BoardSummary[]>("/boards")).data;
  },
  async overview(): Promise<BoardOverview[]> {
    return (await api.get<BoardOverview[]>("/boards/overview")).data;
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
  /** Every field, in the new order. */
  async arrangeFields(id: string, fields: BoardField[]): Promise<Board> {
    return (await api.put<Board>(`/boards/${id}/fields`, { fields: fields.map(({ key, isHidden }) => ({ key, isHidden })) })).data;
  },
  async archive(id: string): Promise<Board> {
    return (await api.post<Board>(`/boards/${id}/archive`)).data;
  },
  async restore(id: string): Promise<Board> {
    return (await api.post<Board>(`/boards/${id}/restore`)).data;
  },
  /** For good, with everything on it; only an archived board (#172). */
  async remove(id: string): Promise<void> {
    await api.delete(`/boards/${id}`);
  },
  /** With `previewDays`: how many a run would archive with that many days, before saving it. */
  async getAutoArchive(id: string, previewDays?: number): Promise<AutoArchive> {
    return (await api.get<AutoArchive>(`/boards/${id}/auto-archive`, { params: { days: previewDays } })).data;
  },
  async setAutoArchive(id: string, days: number | null): Promise<AutoArchive> {
    return (await api.put<AutoArchive>(`/boards/${id}/auto-archive`, { days })).data;
  },
};

/** Auto-archive of done tickets (#68): `days` null is off; `wouldArchive` is what a run now would archive. */
export interface AutoArchive {
  days: number | null;
  wouldArchive: number;
}

export const MAX_AUTO_ARCHIVE_DAYS = 365;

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

/** Home's boards for TanStack Query (#166): the page and the router's early request share it. */
export const boardOverviewQuery = { queryKey: ["boards", "overview"] as const, queryFn: () => boardService.overview() };
