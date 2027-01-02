import type { Component } from "vue";

/**
 * The in-app help (#65): one page per topic, in reading order. Written against the finished feature
 * set (business-rules in the vault); change a page when the behaviour it describes changes.
 */
export const HELP_TOPICS = [
  { slug: "boards", title: "Boards and columns", summary: "Boards, their columns, members, own fields and description templates, importing from Trello, and who changed what." },
  { slug: "tickets", title: "Tickets and the side panel", summary: "Creating tickets, the fields, due dates, saving, and changing several at once." },
  { slug: "backlog", title: "Backlog and drag-and-drop", summary: "Planning in the backlog, moving cards, and using a phone." },
  { slug: "people", title: "Assignees, swimlanes and watchers", summary: "Who works on a ticket, grouping by person, and who gets told." },
  { slug: "finding", title: "Labels, filters and search", summary: "Labels, the filter bar, saved filters, searching, My tasks, and the calendar, also in your own." },
  { slug: "writing", title: "Descriptions, comments and files", summary: "Formatting, starting from a template, images, comments and attachments." },
  { slug: "archive", title: "Archive or delete", summary: "Archiving, restoring, deleting, auto-archive and archived boards." },
  { slug: "recurring", title: "Recurring tickets", summary: "Tickets that create themselves on a schedule." },
  { slug: "notifications", title: "Notifications and reminders", summary: "Which emails you get and how to change them." },
  { slug: "assistants", title: "AI assistants", summary: "Letting Claude or another assistant read and update tickets for you." },
  { slug: "roles", title: "Roles and permissions", summary: "Who can do what, inviting people, the workspace's settings, and your own account." },
] as const;

export type HelpTopic = (typeof HELP_TOPICS)[number]["slug"];

/** Each topic's page, loaded when it is opened. */
export const HELP_PAGES: Record<HelpTopic, () => Promise<{ default: Component }>> = {
  boards: () => import("./topics/BoardsTopic.vue"),
  tickets: () => import("./topics/TicketsTopic.vue"),
  backlog: () => import("./topics/BacklogTopic.vue"),
  people: () => import("./topics/PeopleTopic.vue"),
  finding: () => import("./topics/FindingTopic.vue"),
  writing: () => import("./topics/WritingTopic.vue"),
  archive: () => import("./topics/ArchiveTopic.vue"),
  recurring: () => import("./topics/RecurringTopic.vue"),
  notifications: () => import("./topics/NotificationsTopic.vue"),
  assistants: () => import("./topics/AssistantsTopic.vue"),
  roles: () => import("./topics/RolesTopic.vue"),
};

export const helpTopic = (slug: unknown) => HELP_TOPICS.find((t) => t.slug === slug);

/**
 * Each topic's source, for the Ask box (#125): it searches the pages' own text, so an answer can't
 * drift from what the page says. Loaded only when someone asks something.
 */
export const HELP_SOURCES: Record<HelpTopic, () => Promise<{ default: string }>> = {
  boards: () => import("./topics/BoardsTopic.vue?raw"),
  tickets: () => import("./topics/TicketsTopic.vue?raw"),
  backlog: () => import("./topics/BacklogTopic.vue?raw"),
  people: () => import("./topics/PeopleTopic.vue?raw"),
  finding: () => import("./topics/FindingTopic.vue?raw"),
  writing: () => import("./topics/WritingTopic.vue?raw"),
  archive: () => import("./topics/ArchiveTopic.vue?raw"),
  recurring: () => import("./topics/RecurringTopic.vue?raw"),
  notifications: () => import("./topics/NotificationsTopic.vue?raw"),
  assistants: () => import("./topics/AssistantsTopic.vue?raw"),
  roles: () => import("./topics/RolesTopic.vue?raw"),
};
