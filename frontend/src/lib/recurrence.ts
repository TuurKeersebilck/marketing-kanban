import { formatDay } from "@/lib/activity";
import { WEEKDAYS, type Frequency, type RecurrenceRule, type Weekday } from "@/services/recurring";

/** The choices in the form; "custom" is every N days, weeks, months or years. */
export type Preset = "daily" | "every2days" | "weekly" | "every2weeks" | "monthly" | "yearly" | "custom";

export const PRESETS: { id: Preset; label: string }[] = [
  { id: "daily", label: "Every day" },
  { id: "every2days", label: "Every 2 days" },
  { id: "weekly", label: "Every week" },
  { id: "every2weeks", label: "Every 2 weeks" },
  { id: "monthly", label: "Every month" },
  { id: "yearly", label: "Every year" },
  { id: "custom", label: "Custom" },
];

const PRESET_RULES: Record<Exclude<Preset, "custom">, [Frequency, number]> = {
  daily: ["Daily", 1],
  every2days: ["Daily", 2],
  weekly: ["Weekly", 1],
  every2weeks: ["Weekly", 2],
  monthly: ["Monthly", 1],
  yearly: ["Yearly", 1],
};

/** The preset a rule matches; anything else is custom. */
export function presetOf(frequency: Frequency, interval: number): Preset {
  const match = (Object.entries(PRESET_RULES) as [Preset, [Frequency, number]][]).find(([, [f, n]]) => f === frequency && n === interval);
  return match?.[0] ?? "custom";
}

/** Frequency and interval for a preset; custom keeps what it had. */
export function ruleOf(preset: Preset, current: { frequency: Frequency; interval: number }): { frequency: Frequency; interval: number } {
  if (preset === "custom") return current;
  const [frequency, interval] = PRESET_RULES[preset];
  return { frequency, interval };
}

/** "2026-12-11" → "Friday". */
export function weekdayOf(iso: string): Weekday {
  const [y, m, d] = iso.split("-").map(Number);
  const day = new Date(Date.UTC(y!, m! - 1, d!)).getUTCDay(); // 0 = Sunday
  return WEEKDAYS[(day + 6) % 7]!;
}

export function dayOfMonth(iso: string): number {
  return Number(iso.split("-")[2]);
}

const short = (d: Weekday) => d.slice(0, 3);

function list(items: string[]): string {
  return items.length <= 1 ? (items[0] ?? "") : `${items.slice(0, -1).join(", ")} and ${items.at(-1)}`;
}

function ordinal(n: number): string {
  const tens = n % 100;
  if (tens >= 11 && tens <= 13) return `${n}th`;
  return `${n}${({ 1: "st", 2: "nd", 3: "rd" } as Record<number, string>)[n % 10] ?? "th"}`;
}

const UNITS: Record<Frequency, [string, string]> = {
  Daily: ["day", "days"],
  Weekly: ["week", "weeks"],
  Monthly: ["month", "months"],
  Yearly: ["year", "years"],
};

/** "Every 2 weeks on Mon and Thu", "Every month on the 31st (the last day in shorter months)", "…, until 31 Dec 2026". */
export function describeRecurrence(rule: RecurrenceRule): string {
  const [one, many] = UNITS[rule.frequency];
  let text = rule.interval === 1 ? `Every ${one}` : `Every ${rule.interval} ${many}`;
  if (rule.frequency === "Weekly") {
    const days = WEEKDAYS.filter((d) => rule.weekdays.includes(d));
    if (days.length === 7) text += " on every day";
    else if (days.length) text += ` on ${list(days.map(short))}`;
  } else if (rule.frequency === "Monthly" && rule.monthDay) {
    text += ` on the ${ordinal(rule.monthDay)}`;
    if (rule.monthDay > 28) text += " (the last day in shorter months)";
  } else if (rule.frequency === "Yearly") {
    const [, m, d] = rule.startDate.split("-").map(Number);
    text += ` on ${new Date(2000, m! - 1, d!).toLocaleDateString(undefined, { day: "numeric", month: "short" })}`;
  }
  if (rule.endDate) text += `, until ${formatDay(rule.endDate)}`;
  return text;
}
