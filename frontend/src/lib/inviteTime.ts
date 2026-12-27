/** Whole calendar days from today to that moment's day; 0 is today. */
export function daysUntil(iso: string, now: Date = new Date()): number {
  const day = (d: Date) => Date.UTC(d.getFullYear(), d.getMonth(), d.getDate());
  return Math.round((day(new Date(iso)) - day(now)) / 86_400_000);
}

/**
 * How long an invitation still works, in calendar days like a due date: "7 days left" on the day it is sent, "Expires
 * today" on the last one, "Expired" from the exact moment the link stops working.
 */
export function inviteTimeLeft(expiresAt: string, now: Date = new Date()): string {
  const end = new Date(expiresAt);
  if (end <= now) return "Expired";
  const days = daysUntil(expiresAt, now);
  if (days === 0) return "Expires today";
  return days === 1 ? "1 day left" : `${days} days left`;
}

export const isExpired = (expiresAt: string, now: Date = new Date()): boolean => new Date(expiresAt) <= now;
