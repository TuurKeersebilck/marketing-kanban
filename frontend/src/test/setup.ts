import { afterEach, beforeEach, vi } from "vitest";

beforeEach(() => {
  localStorage.clear();
});

afterEach(() => {
  // Composables keep module-level state, so anything a test leaves behind would otherwise
  // leak into the next one through the shared module instance.
  vi.clearAllMocks();
  localStorage.clear();
});

// AutoAnimate (#174) runs in jsdom (it has ResizeObserver) but jsdom can't play animations, so a removed list
// item would stay in the page. Tests check what the app does, not the animation: an empty directive here.
vi.mock("@/lib/autoAnimate", () => ({ vAutoAnimate: {} }));
