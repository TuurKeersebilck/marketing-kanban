import { api } from "./api";
import type { Me } from "./auth";
import type { BoardRole } from "./users";

export interface InviteDetails {
  email: string;
  workspaceName: string;
  boards: string[];
}

export interface InviteResult {
  outcome: "Invited" | "AddedToBoard";
  email: string;
}

export const inviteService = {
  async inviteToWorkspace(email: string): Promise<InviteResult> {
    return (await api.post<InviteResult>("/invites", { email })).data;
  },
  /** Board Admins: an existing account is added to the board at once, an unknown email gets an invite. */
  async inviteToBoard(boardId: string, email: string, role: BoardRole): Promise<InviteResult> {
    return (await api.post<InviteResult>(`/boards/${boardId}/invites`, { email, role })).data;
  },
  async lookup(token: string): Promise<InviteDetails> {
    return (await api.post<InviteDetails>("/invites/lookup", { token })).data;
  },
  async accept(token: string, displayName: string, password: string): Promise<Me> {
    return (await api.post<Me>("/invites/accept", { token, displayName, password })).data;
  },
};
