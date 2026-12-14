/**
 * A stable colour for a key: a board's monogram (from its prefix) and a person's initials (from their name)
 * show the same colour everywhere without storing anything. Renaming changes the colour too.
 */
const SWATCHES = [
  "bg-[oklch(0.88_0.08_35)] text-[oklch(0.35_0.09_35)] dark:bg-[oklch(0.38_0.08_35)] dark:text-[oklch(0.92_0.06_35)]",
  "bg-[oklch(0.88_0.08_75)] text-[oklch(0.36_0.08_70)] dark:bg-[oklch(0.4_0.07_75)] dark:text-[oklch(0.93_0.06_80)]",
  "bg-[oklch(0.89_0.1_125)] text-[oklch(0.35_0.08_130)] dark:bg-[oklch(0.4_0.08_130)] dark:text-[oklch(0.93_0.1_125)]",
  "bg-[oklch(0.87_0.07_170)] text-[oklch(0.34_0.07_175)] dark:bg-[oklch(0.38_0.06_175)] dark:text-[oklch(0.92_0.06_170)]",
  "bg-[oklch(0.87_0.06_230)] text-[oklch(0.35_0.08_240)] dark:bg-[oklch(0.38_0.07_240)] dark:text-[oklch(0.92_0.05_230)]",
  "bg-[oklch(0.86_0.07_290)] text-[oklch(0.36_0.1_290)] dark:bg-[oklch(0.38_0.08_290)] dark:text-[oklch(0.92_0.05_290)]",
  "bg-[oklch(0.88_0.07_340)] text-[oklch(0.37_0.1_345)] dark:bg-[oklch(0.38_0.08_345)] dark:text-[oklch(0.92_0.05_345)]",
  "bg-[oklch(0.88_0.02_300)] text-[oklch(0.34_0.02_285)] dark:bg-[oklch(0.34_0.01_285)] dark:text-[oklch(0.92_0.01_300)]",
] as const;

export function swatchClass(key: string): string {
  let hash = 0;
  for (const ch of key.toUpperCase()) hash = (hash * 31 + ch.charCodeAt(0)) >>> 0;
  return SWATCHES[hash % SWATCHES.length]!;
}
