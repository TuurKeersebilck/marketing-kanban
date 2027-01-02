import type { LocationQuery, LocationQueryRaw } from "vue-router";
import { ACTIVITY_KINDS, type ActivityFilters, type ActivityKind } from "@/services/activity";
import { ticketNumberFromKey } from "@/services/tickets";

/**
 * What the Activity page shows (business-rules#Activity). In the address like the board's own filters, so it survives
 * opening a ticket and going back, and can be shared: `?person=<id>|automation&ticket=12&kind=Labels&deleted=1`.
 */
export interface ActivityView extends ActivityFilters {
  /** Only what was deleted and can still be restored. */
  deleted: boolean;
}

export const NO_ACTIVITY_FILTERS: ActivityView = { person: null, ticket: null, kind: null, deleted: false };

export const ACTIVITY_KIND_LABELS: Record<ActivityKind, string> = {
  Tickets: "Tickets",
  Comments: "Comments",
  Files: "Files",
  Columns: "Columns",
  Labels: "Labels",
  Fields: "Fields",
  Templates: "Description templates",
  RecurringTickets: "Recurring tickets",
  Members: "Members",
  Settings: "Board name and settings",
};

/** "SOC-012", "soc-12" or just "12" → 12. Null for anything else, also for another board's key. */
export function parseTicketNumber(text: string, prefix: string): number | null {
  const value = text.trim();
  const number = /^\d{1,9}$/.test(value) ? Number(value) : ticketNumberFromKey(value, prefix);
  return number || null;
}

const PERSON = /^(automation|[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12})$/i;
const one = (raw: LocationQuery[string] | undefined) => (typeof raw === "string" ? raw : "");

/** What the address says; what can't mean anything is left out, so the server isn't asked for it. */
export function parseActivityView(query: LocationQuery, prefix: string): ActivityView {
  const [person, kind] = [one(query.person), one(query.kind)];
  return {
    person: PERSON.test(person) ? person.toLowerCase() : null,
    ticket: parseTicketNumber(one(query.ticket), prefix),
    kind: (ACTIVITY_KINDS as readonly string[]).includes(kind) ? (kind as ActivityKind) : null,
    deleted: query.deleted === "1",
  };
}

/** The query with this in place of what was there; other keys stay. */
export function activityViewToQuery(view: ActivityView, query: LocationQuery = {}): LocationQueryRaw {
  const next: LocationQueryRaw = { ...query };
  for (const key of ["person", "ticket", "kind"] as const) {
    if (view[key]) next[key] = String(view[key]);
    else delete next[key];
  }
  if (view.deleted) next.deleted = "1";
  else delete next.deleted;
  return next;
}
