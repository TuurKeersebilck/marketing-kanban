import { computed, ref, watch } from "vue";

export type ThemePreference = "light" | "dark" | "system";

const STORAGE_KEY = "theme";

function readPreference(): ThemePreference {
  const stored = localStorage.getItem(STORAGE_KEY);
  return stored === "light" || stored === "dark" ? stored : "system";
}

const media = typeof window !== "undefined" && window.matchMedia ? window.matchMedia("(prefers-color-scheme: dark)") : null;

const preference = ref<ThemePreference>(readPreference());
const systemDark = ref(media?.matches ?? false);
media?.addEventListener("change", (e) => (systemDark.value = e.matches));

const isDark = computed(() => (preference.value === "system" ? systemDark.value : preference.value === "dark"));

watch(
  isDark,
  (dark) => document.documentElement.classList.toggle("dark", dark),
  { immediate: true },
);
watch(preference, (value) => {
  if (value === "system") localStorage.removeItem(STORAGE_KEY);
  else localStorage.setItem(STORAGE_KEY, value);
});

/** Light, dark or follow the OS. Module-level state: every caller shares one preference. */
export function useTheme() {
  const setTheme = (value: ThemePreference) => (preference.value = value);
  return { preference, isDark, setTheme };
}
