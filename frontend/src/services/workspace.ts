import { api } from "./api";

/** Public: also shown on the login page. */
export interface WorkspaceInfo {
  name: string;
  logoUrl: string | null;
}

export interface WorkspacePublicInfo extends WorkspaceInfo {
  /** Whether Google is there next to passwords: set on the server (#200, #214). */
  googleSignIn: boolean;
  /** Whether there is a page at /privacy and /terms (#239). */
  hasPrivacyNotice: boolean;
  hasTerms: boolean;
}

export interface WorkspaceSettings extends WorkspaceInfo {
  timeZone: string;
  /** Whether people may connect AI assistants (#156). */
  mcpEnabled: boolean;
}

export const MAX_LOGO_BYTES = 2 * 1024 * 1024;
export const LOGO_TYPES = ["image/png", "image/jpeg", "image/webp"];

export const workspaceService = {
  async info(): Promise<WorkspacePublicInfo> {
    return (await api.get<WorkspacePublicInfo>("/workspace")).data;
  },
  async settings(): Promise<WorkspaceSettings> {
    return (await api.get<WorkspaceSettings>("/settings/workspace")).data;
  },
  async update(name: string, timeZone: string): Promise<WorkspaceSettings> {
    return (await api.put<WorkspaceSettings>("/settings/workspace", { name, timeZone })).data;
  },
  async setMcpEnabled(enabled: boolean): Promise<WorkspaceSettings> {
    return (await api.put<WorkspaceSettings>("/settings/mcp", { enabled })).data;
  },
  async uploadLogo(file: File): Promise<WorkspaceSettings> {
    const form = new FormData();
    form.append("logo", file);
    // The shared instance defaults to JSON, which would make axios serialize the form as JSON.
    return (await api.put<WorkspaceSettings>("/settings/workspace/logo", form, {
      headers: { "Content-Type": "multipart/form-data" },
    })).data;
  },
  async removeLogo(): Promise<WorkspaceSettings> {
    return (await api.delete<WorkspaceSettings>("/settings/workspace/logo")).data;
  },
};
