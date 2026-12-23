import { api } from "./api";
import type { Me } from "./auth";
import type { BoardRole, WorkspaceRole } from "./users";

export interface InviteDetails {
  email: string;
  workspaceName: string;
  workspaceRole: WorkspaceRole;
  boards: string[];
}

/** A board an invitation gives access to. */
export interface InviteBoard {
  boardId: string;
  role: BoardRole;
}

export interface InviteResult {
  outcome: "Invited" | "AddedToBoard";
  email: string;
}

export const inviteService = {
  /** Workspace Admins: with the role and boards the person gets when they accept (#190). */
  async inviteToWorkspace(email: string, workspaceRole: WorkspaceRole, boards: InviteBoard[]): Promise<InviteResult> {
    return (await api.post<InviteResult>("/invites", { email, workspaceRole, boards })).data;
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
