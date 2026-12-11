import { api } from "./api";

/** Backend NotificationEvent, in the order the settings list them. */
export type NotificationEvent = "Assigned" | "StatusChanged" | "DueDateChanged" | "Commented";

export const NOTIFICATION_EVENTS: { event: NotificationEvent; label: string; description: string }[] = [
  { event: "Assigned", label: "Assigned to you", description: "Someone assigns you to a ticket." },
  { event: "StatusChanged", label: "Status changes", description: "A ticket you watch moves to another column." },
  { event: "DueDateChanged", label: "Due date changes", description: "A ticket you watch gets a new due date, or loses it." },
  { event: "Commented", label: "New comments", description: "Someone comments on a ticket you watch." },
];

export interface NotificationDefault {
  event: NotificationEvent;
  enabled: boolean;
}

/** `enabled` null: follow the workspace default, which is `default`. */
export interface NotificationPreference {
  event: NotificationEvent;
  enabled: boolean | null;
  default: boolean;
}

export const notificationService = {
  async defaults(): Promise<NotificationDefault[]> {
    return (await api.get<NotificationDefault[]>("/settings/notifications")).data;
  },
  async setDefault(event: NotificationEvent, enabled: boolean): Promise<NotificationDefault[]> {
    return (await api.put<NotificationDefault[]>(`/settings/notifications/${event}`, { enabled })).data;
  },
  async mine(): Promise<NotificationPreference[]> {
    return (await api.get<NotificationPreference[]>("/me/notifications")).data;
  },
  /** null: forget the choice and follow the workspace default again. */
  async setMine(event: NotificationEvent, enabled: boolean | null): Promise<NotificationPreference[]> {
    return enabled === null
      ? (await api.delete<NotificationPreference[]>(`/me/notifications/${event}`)).data
      : (await api.put<NotificationPreference[]>(`/me/notifications/${event}`, { enabled })).data;
  },
};
