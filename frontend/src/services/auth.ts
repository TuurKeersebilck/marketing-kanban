import { gettingNewSession, newSessionArrived } from "@/lib/newSession";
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
  /** Your profile picture (#139); null: initials. */
  avatarUrl: string | null;
  /** False for someone who signs in with Google: an account has one way in at a time (#214). */
  hasPassword: boolean;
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
  async resetPassword(token: string, password: string): Promise<PasswordChanged> {
    return (await api.post<PasswordChanged>("/auth/reset-password", { token, password })).data;
  },
  /** Google sign-in (#200): gives Google's address to go to. A token is the one from an emailed link. */
  async startGoogle(start: GoogleStart): Promise<string> {
    return (await api.post<{ url: string }>("/auth/google", start)).data.url;
  },
  /** A link to connect a Google account. Like forgotPassword, never says whether the account exists. */
  async connectLink(email: string): Promise<void> {
    await api.post("/auth/connect-link", { email });
  },
  async me(): Promise<Me> {
    await newSessionArrived();
    return (await api.get<Me>("/auth/me")).data;
  },
  /** Settings → Account: your own display name. Returns the updated profile. */
  async updateMe(displayName: string): Promise<Me> {
    return (await api.put<Me>("/auth/me", { displayName })).data;
  },
  /** Settings → Account (#139): an already cropped and scaled picture (lib/avatarImage). Returns the updated profile. */
  async uploadAvatar(picture: Blob): Promise<Me> {
    const form = new FormData();
    form.append("avatar", picture, picture.type === "image/webp" ? "avatar.webp" : "avatar.png");
    // The shared instance defaults to JSON, which would make axios serialize the form as JSON.
    return (await api.put<Me>("/auth/me/avatar", form, { headers: { "Content-Type": "multipart/form-data" } })).data;
  },
  async removeAvatar(): Promise<Me> {
    return (await api.delete<Me>("/auth/me/avatar")).data;
  },
  /** Signs out every session; this browser gets a new one with the answer. */
  async changePassword(currentPassword: string, newPassword: string): Promise<PasswordChanged> {
    return (await gettingNewSession(() => api.post<PasswordChanged>("/auth/change-password", { currentPassword, newPassword }))).data;
  },
};

export interface GoogleStart {
  flow: "Login" | "Invite" | "Connect";
  token?: string;
  returnTo?: string;
  /** Ask which account, also when the browser knows only one: after a wrong one. */
  chooseAccount?: boolean;
}

/** A new password disconnects every connected AI assistant (#156) and turns off the calendar feed (#260); the page says so (#178). */
export interface PasswordChanged {
  disconnectedAssistants: number;
  calendarFeedEnded: boolean;
}

/** What else stopped working, after "signed out"; "" for nothing. */
export function alsoEnded({ disconnectedAssistants: count, calendarFeedEnded }: PasswordChanged): string {
  const which = count === 1 ? "Your connected AI assistant was" : `Your ${count} connected AI assistants were`;
  return [
    count > 0 && `${which} disconnected too: connect ${count === 1 ? "it" : "them"} again under Settings, AI assistants.`,
    calendarFeedEnded && "Your calendar feed was turned off too: turn it on again under Settings, Calendar feed, and add the new address to your calendar.",
  ].filter(Boolean).join(" ");
}
