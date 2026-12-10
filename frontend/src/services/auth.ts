import { api } from "./api";

/** Workspace-scope permissions (backend Permission enum). Board permissions arrive with boards. */
export type WorkspacePermission = "WorkspaceManageUsers" | "WorkspaceManageSettings" | "BoardCreate";

export interface Me {
  id: string;
  email: string;
  displayName: string;
  workspaceRole: "Admin" | "Member";
  workspacePermissions: WorkspacePermission[];
}

/** The session lives in an HttpOnly cookie the browser handles: these calls never see a token. */
export const authService = {
  async login(email: string, password: string): Promise<Me> {
    return (await api.post<Me>("/auth/login", { email, password })).data;
  },
  async logout(): Promise<void> {
    await api.post("/auth/logout");
  },
  async me(): Promise<Me> {
    return (await api.get<Me>("/auth/me")).data;
  },
};
