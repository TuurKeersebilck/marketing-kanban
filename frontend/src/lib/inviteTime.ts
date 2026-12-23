/**
 * How long an invitation still works, in calendar days like a due date: "7 days left" on the day it is sent, "Expires
 * today" on the last one, "Expired" from the exact moment the link stops working.
 */
export function inviteTimeLeft(expiresAt: string, now: Date = new Date()): string {
  const end = new Date(expiresAt);
  if (end <= now) return "Expired";
  const day = (d: Date) => Date.UTC(d.getFullYear(), d.getMonth(), d.getDate());
  const days = Math.round((day(end) - day(now)) / 86_400_000);
  if (days === 0) return "Expires today";
  return days === 1 ? "1 day left" : `${days} days left`;
}

export const isExpired = (expiresAt: string, now: Date = new Date()): boolean => new Date(expiresAt) <= now;
