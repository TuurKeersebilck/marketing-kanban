import { api } from "./api";

/** Backend NotificationEvent, in the order the settings list them. */
export type NotificationEvent =
  | "Assigned"
  | "StatusChanged"
  | "DueDateChanged"
  | "Commented"
  | "Mentioned"
  | "DueTomorrow"
  | "DueToday"
  | "Overdue"
  | "RemindersForWatched";

export const NOTIFICATION_EVENTS: { event: NotificationEvent; label: string; description: string }[] = [
  { event: "Assigned", label: "Assigned to you", description: "Someone assigns you to a ticket." },
  { event: "StatusChanged", label: "Status changes", description: "A ticket you watch moves to another column." },
  { event: "DueDateChanged", label: "Due date changes", description: "A ticket you watch gets a new due date, or loses it." },
  { event: "Commented", label: "New comments", description: "Someone comments on a ticket you watch." },
  { event: "Mentioned", label: "Mentions", description: "Someone @mentions you in a comment, also on tickets you don't watch." },
  { event: "DueTomorrow", label: "Due tomorrow", description: "A ticket you're assigned to is due tomorrow." },
  { event: "DueToday", label: "Due today", description: "A ticket you're assigned to is due today." },
  { event: "Overdue", label: "Overdue", description: "A ticket you're assigned to is past its due date (once)." },
  {
    event: "RemindersForWatched",
    label: "Also for tickets I only watch",
    description: "The reminders above for tickets you watch without being assigned, under the bell and by email.",
  },
];

const REMINDERS: NotificationEvent[] = ["DueTomorrow", "DueToday", "Overdue", "RemindersForWatched"];

/** How the settings page groups them. */
export const NOTIFICATION_GROUPS = [
  {
    title: "Ticket updates",
    hint: "About tickets you watch: ones you created or are assigned to, and any you choose to watch. Changes within five minutes come in one email. Your own changes never email you.",
    events: NOTIFICATION_EVENTS.filter((e) => !REMINDERS.includes(e.event)),
  },
  {
    title: "Due-date reminders",
    hint: "From 07:00, one email with everything due. Not for tickets that are done or archived.",
    events: NOTIFICATION_EVENTS.filter((e) => REMINDERS.includes(e.event)),
  },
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
