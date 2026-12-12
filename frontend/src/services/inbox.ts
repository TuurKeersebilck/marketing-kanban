import { api } from "./api";
import type { NotificationEvent } from "./notifications";
import type { UserRef } from "./tickets";

/** One notification under the bell (#95). */
export interface InboxItem {
  id: string;
  event: NotificationEvent;
  /** After the actor's name ("commented: …"), or on its own when there's no actor (reminders: "Due today"). */
  text: string;
  actor: UserRef | null;
  boardId: string;
  boardPrefix: string;
  ticketId: string;
  ticketKey: string;
  ticketTitle: string;
  createdAt: string;
  read: boolean;
}

/** The newest 50; `unread` counts all unread ones. */
export interface Inbox {
  unread: number;
  items: InboxItem[];
}

export const inboxService = {
  async get(): Promise<Inbox> {
    return (await api.get<Inbox>("/me/inbox")).data;
  },
  /** Also reads every other unread one about the same ticket. */
  async read(id: string): Promise<void> {
    await api.post(`/me/inbox/${id}/read`);
  },
  async readAll(): Promise<void> {
    await api.post("/me/inbox/read-all");
  },
};
