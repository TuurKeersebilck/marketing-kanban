import { CalendarDays, Calendar, CircleChevronDown, Flag, Hash, SquareCheck, Tag, Type, UserRound, Users } from "@lucide/vue";
import type { Component } from "vue";
import type { BoardField, CustomFieldType } from "@/services/boards";

/** The built-in properties of the ticket panel (#196), in the default order. Backend: TicketFields. */
export const TICKET_FIELDS: Record<string, { label: string; icon: Component }> = {
  assignees: { label: "Assignees", icon: Users },
  reporter: { label: "Reporter", icon: UserRound },
  labels: { label: "Labels", icon: Tag },
  dueDate: { label: "Due date", icon: CalendarDays },
  priority: { label: "Priority", icon: Flag },
};

/** What a board can add itself (#197). */
export const CUSTOM_FIELD_TYPES: Record<CustomFieldType, { label: string; icon: Component; hint: string }> = {
  Text: { label: "Text", icon: Type, hint: "A short text, up to 500 characters." },
  Number: { label: "Number", icon: Hash, hint: "A number with up to 2 decimals, like a budget." },
  Date: { label: "Date", icon: Calendar, hint: "A day. Only the ticket's due date sends reminders." },
  Dropdown: { label: "Dropdown", icon: CircleChevronDown, hint: "One choice from a list you make." },
  Checkbox: { label: "Checkbox", icon: SquareCheck, hint: "Yes or no." },
};

export const fieldLabel = (f: BoardField) => f.name ?? TICKET_FIELDS[f.key]?.label ?? f.key;
export const fieldIcon = (f: BoardField) => (f.type ? CUSTOM_FIELD_TYPES[f.type]?.icon : TICKET_FIELDS[f.key]?.icon);

/**
 * What people type as a number, as the server stores it (1250.5); null when it isn't one. Point and comma both work, for
 * decimals and for thousands: with at most 2 decimals, three digits after one can only be thousands.
 */
export function parseNumber(text: string): string | null {
  // Spaces and apostrophes group thousands in some languages; the marks set writing direction.
  const typed = text.replace(/[\s'’\u200e\u200f\u061c]/g, "").replace("\u2212", "-");
  const match = /^(-?)([\d.,]*?)(?:([.,])(\d{1,2}))?$/.exec(typed);
  if (!match) return null;
  const [, sign, whole = "", point, decimals = ""] = match;
  // Groups of three, or as in India: 12,34,567.
  const separator = /^[1-9]\d{0,2}([.,])\d{3}(?:\1\d{3})*$/.exec(whole)?.[1] ?? /^[1-9]\d?([.,])(?:\d{2}\1)+\d{3}$/.exec(whole)?.[1];
  if (separator ? separator === point : !/^\d*$/.test(whole)) return null;
  if (!whole && !decimals) return null;
  const digits = whole.replace(/[.,]/g, "").replace(/^0+(?=\d)/, "") || "0";
  if (digits.length > 12) return null; // the server's limit
  const fraction = decimals.replace(/0+$/, "");
  const number = fraction ? `${digits}.${fraction}` : digits;
  return sign && number !== "0" ? `-${number}` : number;
}

/** 1250.5 → 1,250.5 or 1.250,5, as the browser's language writes it. parseNumber reads it back. */
export function formatNumber(stored: string, language?: string): string {
  return new Intl.NumberFormat(language, { maximumFractionDigits: 2, numberingSystem: "latn" } as Intl.NumberFormatOptions).format(Number(stored));
}

/** The days a date field takes (backend CustomField.TryRead). */
export const FIELD_MIN_DAY = "1900-01-01";
export const FIELD_MAX_DAY = "2200-12-31";
/** Typing the year 2027 passes through 0002, 0020 and 0202: days nobody means, that shouldn't be saved on the way. */
export const isPlausibleDay = (day: string) => day >= FIELD_MIN_DAY && day <= FIELD_MAX_DAY;
