import { nextTick } from "vue";
import { beforeEach, describe, expect, it, vi } from "vitest";

// useTheme keeps module-level state, so each test loads a fresh copy of the module.
async function loadTheme(systemDark = false) {
  vi.resetModules();
  window.matchMedia = vi.fn().mockReturnValue({ matches: systemDark, addEventListener: vi.fn() }) as never;
  return (await import("@/composables/useTheme")).useTheme();
}

describe("useTheme", () => {
  beforeEach(() => document.documentElement.classList.remove("dark"));

  it("follows the system by default", async () => {
    const theme = await loadTheme(true);

    expect(theme.preference.value).toBe("system");
    expect(theme.isDark.value).toBe(true);
    expect(document.documentElement.classList.contains("dark")).toBe(true);
  });

  it("stores an explicit choice and applies it", async () => {
    const theme = await loadTheme(true);

    theme.setTheme("light");
    await nextTick();

    expect(localStorage.getItem("theme")).toBe("light");
    expect(document.documentElement.classList.contains("dark")).toBe(false);
  });

  it("forgets the stored choice when switching back to system", async () => {
    localStorage.setItem("theme", "dark");
    const theme = await loadTheme(false);
    expect(theme.isDark.value).toBe(true);

    theme.setTheme("system");
    await nextTick();

    expect(localStorage.getItem("theme")).toBeNull();
    expect(theme.isDark.value).toBe(false);
  });
});
