import { afterEach, describe, expect, it, vi } from "vitest";
import { createMemoryHistory, createRouter } from "vue-router";
import { routes } from "@/router";
import { copyText, ticketUrl } from "@/lib/ticketLink";

describe("ticketUrl", () => {
  it("is the board route with the ticket open, so the link opens the panel directly", () => {
    const url = ticketUrl("SOC", "SOC-007", "https://kanban.example.com", "/");
    expect(url).toBe("https://kanban.example.com/b/SOC/SOC-007");

    const router = createRouter({ history: createMemoryHistory(), routes });
    const resolved = router.resolve(new URL(url).pathname);
    expect(resolved.name).toBe("board");
    expect(resolved.params).toMatchObject({ prefix: "SOC", ticketKey: "SOC-007" });
  });
});

describe("copyText", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("uses the Clipboard API when there is one", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", { clipboard: { writeText } });
    expect(await copyText("https://x/b/SOC/SOC-007")).toBe(true);
    expect(writeText).toHaveBeenCalledWith("https://x/b/SOC/SOC-007");
  });

  it("falls back to a selection copy without the Clipboard API (plain HTTP)", async () => {
    vi.stubGlobal("navigator", {});
    const exec = vi.fn().mockReturnValue(true);
    (document as unknown as { execCommand: typeof exec }).execCommand = exec;
    expect(await copyText("link")).toBe(true);
    expect(exec).toHaveBeenCalledWith("copy");
    expect(document.querySelector("textarea")).toBeNull(); // cleaned up
  });

  it("says false when the browser refuses both, so the link can be shown instead", async () => {
    vi.stubGlobal("navigator", { clipboard: { writeText: vi.fn().mockRejectedValue(new Error("denied")) } });
    (document as unknown as { execCommand: () => boolean }).execCommand = () => false;
    expect(await copyText("link")).toBe(false);
  });
});
