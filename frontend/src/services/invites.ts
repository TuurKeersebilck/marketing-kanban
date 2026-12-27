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

/** Not accepted yet, expired ones included (#199). */
export interface OpenInvite {
  id: string;
  email: string;
  workspaceRole: WorkspaceRole;
  boards: { boardId: string; name: string; role: BoardRole }[];
  /** Who sent the newest email: two people can have the same name. */
  invitedById: string;
  invitedBy: string;
  invitedAt: string;
  expiresAt: string;
  /** Goes back with a change: refused when someone changed the invitation meanwhile. */
  version: string;
}

/** What a Board Admin sees of one: only their own board. */
export interface BoardInvite {
  id: string;
  email: string;
  role: BoardRole;
  expiresAt: string;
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
  async list(): Promise<OpenInvite[]> {
    return (await api.get<OpenInvite[]>("/invites")).data;
  },
  /** Sends no email: the link and the time left stay. */
  async change(invite: Pick<OpenInvite, "id" | "version">, workspaceRole: WorkspaceRole, boards: InviteBoard[]): Promise<OpenInvite> {
    return (await api.put<OpenInvite>(`/invites/${invite.id}`, { version: invite.version, workspaceRole, boards })).data;
  },
  /** A new link by email and 7 days again. */
  async resend(id: string): Promise<OpenInvite> {
    return (await api.post<OpenInvite>(`/invites/${id}/resend`)).data;
  },
  async withdraw(id: string): Promise<void> {
    await api.delete(`/invites/${id}`);
  },
  async listForBoard(boardId: string): Promise<BoardInvite[]> {
    return (await api.get<BoardInvite[]>(`/boards/${boardId}/invites`)).data;
  },
  /** Only takes this board off the invitation. */
  async withdrawFromBoard(boardId: string, id: string): Promise<void> {
    await api.delete(`/boards/${boardId}/invites/${id}`);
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
