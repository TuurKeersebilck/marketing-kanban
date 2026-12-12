import { api } from "./api";
import type { Assignee } from "./tickets";

export interface Comment {
  id: string;
  ticketId: string;
  /** A disabled author stays, marked. */
  author: Assignee;
  /** Sanitized by the server: safe to render as HTML. */
  body: string;
  createdAt: string;
  /** Null when it was never edited. */
  editedAt: string | null;
  /** What the server lets the current user do with it. */
  canEdit: boolean;
  canDelete: boolean;
}

/** Characters of HTML the server stores at most (after sanitizing). */
export const COMMENT_MAX_BODY = 10_000;

export const commentService = {
  /** Newest first. */
  async list(boardId: string, ticketId: string): Promise<Comment[]> {
    return (await api.get<Comment[]>(`/boards/${boardId}/tickets/${ticketId}/comments`)).data;
  },
  async add(boardId: string, ticketId: string, body: string): Promise<Comment> {
    return (await api.post<Comment>(`/boards/${boardId}/tickets/${ticketId}/comments`, { body })).data;
  },
  async edit(boardId: string, commentId: string, body: string): Promise<Comment> {
    return (await api.put<Comment>(`/boards/${boardId}/comments/${commentId}`, { body })).data;
  },
  async remove(boardId: string, commentId: string): Promise<void> {
    await api.delete(`/boards/${boardId}/comments/${commentId}`);
  },
};
