import { api } from "./api";

export interface McpCall {
  at: string;
  tool: string;
  target: string | null;
  error: string | null;
}

export interface McpConnection {
  id: string;
  clientName: string;
  redirectHost: string;
  canWrite: boolean;
  createdAt: string;
  lastUsedAt: string | null;
  /** The latest changes and errors, newest first. */
  calls: McpCall[];
}

export interface McpOverview {
  enabled: boolean;
  /** The address to paste into an assistant. */
  url: string;
  connections: McpConnection[];
}

/** Someone's connection as a Workspace Admin sees it: whose, not what it did (#164). */
export interface McpWorkspaceConnection {
  id: string;
  userId: string;
  userName: string;
  userEmail: string | null;
  clientName: string;
  redirectHost: string;
  canWrite: boolean;
  createdAt: string;
  lastUsedAt: string | null;
}

/** What an assistant sends the browser to /connect with (OAuth names in the address, ours in the API). */
export interface ConnectRequest {
  responseType?: string;
  clientId?: string;
  redirectUri?: string;
  codeChallenge?: string;
  codeChallengeMethod?: string;
  state?: string;
  resource?: string;
}

export interface Consent {
  clientName: string;
  redirectHost: string;
  isThisComputer: boolean;
}

/** AI assistants connected to the signed-in user's account (#156). */
export const mcpService = {
  async mine(): Promise<McpOverview> {
    return (await api.get<McpOverview>("/me/mcp")).data;
  },
  async disconnect(id: string): Promise<void> {
    await api.delete(`/me/mcp/${id}`);
  },
  /** Everyone's connections, for Workspace Admins. */
  async all(): Promise<McpWorkspaceConnection[]> {
    return (await api.get<McpWorkspaceConnection[]>("/settings/mcp/connections")).data;
  },
  async disconnectAny(id: string): Promise<void> {
    await api.delete(`/settings/mcp/connections/${id}`);
  },
  async consent(request: ConnectRequest): Promise<Consent> {
    return (await api.get<Consent>("/oauth/authorize", { params: request })).data;
  },
  /** Returns the assistant's address to go back to. */
  async decide(request: ConnectRequest, approve: boolean, canWrite: boolean): Promise<string> {
    return (await api.post<{ redirectTo: string }>("/oauth/authorize", { ...request, approve, canWrite })).data.redirectTo;
  },
};
