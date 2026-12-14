import { api } from "./api";

export const LABEL_COLORS = ["Gray", "Red", "Orange", "Amber", "Green", "Teal", "Blue", "Indigo", "Purple", "Pink"] as const;
export type LabelColor = (typeof LABEL_COLORS)[number];
export const LABEL_MAX_NAME = 30;

/** The server's uniqueness rule: names compare trimmed and ignoring case. */
/** `toUpperCase`, not the locale version: like the server's ToUpperInvariant, so a Turkish locale gives the same answer. */
export const sameLabelName = (a: string, b: string) => a.trim().toUpperCase() === b.trim().toUpperCase();

/** Colours for new labels from the picker, in the order they are handed out: Gray last, it reads as "none". */
const AUTO_COLORS: LabelColor[] = ["Blue", "Green", "Amber", "Purple", "Red", "Teal", "Pink", "Orange", "Indigo", "Gray"];
/** A label created from the picker (#92) gets the colour the board uses least; Board settings can change it. */
export function pickLabelColor(existing: Pick<Label, "color">[]): LabelColor {
  const used = (c: LabelColor) => existing.filter((l) => l.color === c).length;
  return AUTO_COLORS.reduce((best, c) => (used(c) < used(best) ? c : best));
}

export interface Label {
  id: string;
  name: string;
  color: LabelColor;
}

/** Board settings → Labels; everyone on the board can list them. */
export const labelService = {
  async list(boardId: string): Promise<Label[]> {
    return (await api.get<Label[]>(`/boards/${boardId}/labels`)).data;
  },
  async create(boardId: string, name: string, color: LabelColor): Promise<Label> {
    return (await api.post<Label>(`/boards/${boardId}/labels`, { name, color })).data;
  },
  async update(boardId: string, labelId: string, name: string, color: LabelColor): Promise<Label> {
    return (await api.put<Label>(`/boards/${boardId}/labels/${labelId}`, { name, color })).data;
  },
  async remove(boardId: string, labelId: string): Promise<void> {
    await api.delete(`/boards/${boardId}/labels/${labelId}`);
  },
};

/**
 * Chip classes per colour, light and dark: a soft tint with readable text, so a row of labels stays calm
 * next to the ticket title. Literal strings so Tailwind generates them.
 */
export const LABEL_CHIP_CLASSES: Record<LabelColor, string> = {
  Gray: "bg-zinc-500/10 text-zinc-700 dark:bg-zinc-400/15 dark:text-zinc-300",
  Red: "bg-red-500/10 text-red-800 dark:bg-red-400/15 dark:text-red-200",
  Orange: "bg-orange-500/12 text-orange-800 dark:bg-orange-400/15 dark:text-orange-200",
  Amber: "bg-amber-400/18 text-amber-800 dark:bg-amber-400/15 dark:text-amber-200",
  Green: "bg-green-500/12 text-green-800 dark:bg-green-400/15 dark:text-green-200",
  Teal: "bg-teal-500/12 text-teal-800 dark:bg-teal-400/15 dark:text-teal-200",
  Blue: "bg-blue-500/10 text-blue-800 dark:bg-blue-400/15 dark:text-blue-200",
  Indigo: "bg-indigo-500/10 text-indigo-800 dark:bg-indigo-400/15 dark:text-indigo-200",
  Purple: "bg-purple-500/10 text-purple-800 dark:bg-purple-400/15 dark:text-purple-200",
  Pink: "bg-pink-500/10 text-pink-800 dark:bg-pink-400/15 dark:text-pink-200",
};
/** The swatch dot: in the colour picker, the filter menu and on each chip. */
export const LABEL_SWATCH_CLASSES: Record<LabelColor, string> = {
  Gray: "bg-zinc-400", Red: "bg-red-500", Orange: "bg-orange-500", Amber: "bg-amber-400", Green: "bg-green-500",
  Teal: "bg-teal-500", Blue: "bg-blue-500", Indigo: "bg-indigo-500", Purple: "bg-purple-500", Pink: "bg-pink-500",
};
