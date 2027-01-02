import { api } from "./api";

export type WorkspaceRole = "Admin" | "Member";
export type BoardRole = "Admin" | "Member";

export interface UserBoard {
  id: string;
  name: string;
  role: BoardRole;
}

export interface WorkspaceUser {
  id: string;
  displayName: string;
  email: string;
  workspaceRole: WorkspaceRole;
  isDisabled: boolean;
  boards: UserBoard[];
  createdAt: string;
  /** The profile picture (#139), null for initials. */
  avatarUrl: string | null;
}

/** Settings → Users (Workspace Admins). Inviting goes through inviteService.inviteToWorkspace. */
export const userService = {
  async list(): Promise<WorkspaceUser[]> {
    return (await api.get<WorkspaceUser[]>("/users")).data;
  },
  async changeRole(id: string, role: WorkspaceRole): Promise<WorkspaceUser> {
    return (await api.put<WorkspaceUser>(`/users/${id}/role`, { role })).data;
  },
  /** withdrawInvites: the invitations this person sent that still work stop working too (#233). */
  async disable(id: string, withdrawInvites: boolean): Promise<WorkspaceUser> {
    return (await api.post<WorkspaceUser>(`/users/${id}/disable`, { withdrawInvites })).data;
  },
  async enable(id: string): Promise<WorkspaceUser> {
    return (await api.post<WorkspaceUser>(`/users/${id}/enable`)).data;
  },
  /** Their personal data, for good (#240). Only of someone who is disabled; afterwards they aren't in the list anymore. */
  async erase(id: string): Promise<void> {
    await api.post(`/users/${id}/erase`);
  },
};

/** Someone with an account, for a picker. */
export interface UserLookup {
  id: string;
  displayName: string;
  email: string;
}

/** At most 20 people the caller may see, by name or email; without a term the first ones. */
export async function lookupUsers(q: string): Promise<UserLookup[]> {
  return (await api.get<UserLookup[]>("/users/lookup", { params: { q: q || undefined } })).data;
}
