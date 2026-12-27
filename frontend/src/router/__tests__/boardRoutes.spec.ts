import { describe, expect, it } from "vitest";
import { createMemoryHistory, createRouter } from "vue-router";
import { routes } from "@/router";

// The views' own tests use routes made up for them: this is about the real ones.
describe("the addresses of a board", () => {
  const router = createRouter({ history: createMemoryHistory(), routes });

  it.each([
    ["/b/SOC", "board", undefined],
    ["/b/SOC/SOC-012", "board", "SOC-012"],
    ["/b/SOC/backlog/SOC-012", "board-backlog", "SOC-012"],
    ["/b/SOC/archived/SOC-012", "board-archived", "SOC-012"],
    ["/b/SOC/recurring", "board-recurring", undefined],
    ["/b/SOC/activity", "board-activity", undefined],
    ["/b/SOC/activity/SOC-012", "board-activity", "SOC-012"],
    ["/b/SOC/settings", "board-settings", undefined],
    ["/b/SOC/activity/something", "not-found", undefined],
  ])("%s is %s", (path, name, ticketKey) => {
    const found = router.resolve(path);
    expect(found.name).toBe(name);
    expect(found.params.ticketKey || undefined).toBe(ticketKey);
    if (name !== "not-found") expect(router.resolve({ name, params: { prefix: "SOC", ticketKey } }).path).toBe(path);
  });
});
