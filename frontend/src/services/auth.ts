import { api } from "./api";

/** Workspace-scope permissions (backend Permission enum). Board permissions arrive with boards. */
export type WorkspacePermission = "WorkspaceManageUsers" | "WorkspaceManageSettings" | "BoardCreate";

export interface Me {
  id: string;
  email: string;
  displayName: string;
  workspaceRole: "Admin" | "Member";
  workspacePermissions: WorkspacePermission[];
  /** IANA zone of the workspace: "today" for due dates is the date there. */
  workspaceTimeZone: string;
}

/** The session lives in an HttpOnly cookie the browser handles: these calls never see a token. */
export const authService = {
  async login(email: string, password: string): Promise<Me> {
    return (await api.post<Me>("/auth/login", { email, password })).data;
  },
  async logout(): Promise<void> {
    await api.post("/auth/logout");
  },
  /** Always succeeds: the server never says whether the email has an account. */
  async forgotPassword(email: string): Promise<void> {
    await api.post("/auth/forgot-password", { email });
  },
  async resetPassword(token: string, password: string): Promise<void> {
    await api.post("/auth/reset-password", { token, password });
  },
  async me(): Promise<Me> {
    return (await api.get<Me>("/auth/me")).data;
  },
  /** Settings → Account: your own display name. Returns the updated profile. */
  async updateMe(displayName: string): Promise<Me> {
    return (await api.put<Me>("/auth/me", { displayName })).data;
  },
  /** Signs out every other session; this one stays signed in. */
  async changePassword(currentPassword: string, newPassword: string): Promise<void> {
    await api.post("/auth/change-password", { currentPassword, newPassword });
  },
};
