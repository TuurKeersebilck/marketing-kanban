import { CalendarDays, Flag, Tag, UserRound, Users } from "@lucide/vue";
import type { Component } from "vue";

/** The built-in properties of the ticket panel (#196), in the default order. Backend: TicketFields. */
export const TICKET_FIELDS: Record<string, { label: string; icon: Component }> = {
  assignees: { label: "Assignees", icon: Users },
  reporter: { label: "Reporter", icon: UserRound },
  labels: { label: "Labels", icon: Tag },
  dueDate: { label: "Due date", icon: CalendarDays },
  priority: { label: "Priority", icon: Flag },
};
