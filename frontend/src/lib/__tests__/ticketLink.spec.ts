import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createMemoryHistory, createRouter } from "vue-router";
import { routes } from "@/router";
import { copyText, ticketUrl } from "@/lib/ticketLink";

describe("ticketUrl", () => {
  it("is the board route with the ticket open, so the link opens the panel directly", () => {
    const url = ticketUrl("SOC", 7, "https://kanban.example.com");
    expect(url).toBe("https://kanban.example.com/b/SOC/SOC-007");

    const router = createRouter({ history: createMemoryHistory(), routes });
    const resolved = router.resolve(new URL(url).pathname);
    expect(resolved.name).toBe("board");
    expect(resolved.params).toMatchObject({ prefix: "SOC", ticketKey: "SOC-007" });
  });

  it("builds the key from the prefix it is given, so prefix and key always match", () => {
    expect(ticketUrl("NEW", 1234, "https://k.example")).toBe("https://k.example/b/NEW/NEW-1234");
  });
});

describe("copyText", () => {
  const doc = document as unknown as { execCommand?: (cmd: string) => boolean };
  let original: typeof doc.execCommand;
  beforeEach(() => (original = doc.execCommand));
  afterEach(() => {
    vi.unstubAllGlobals();
    doc.execCommand = original;
    document.body.innerHTML = "";
  });

  it("uses the Clipboard API when there is one", async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    vi.stubGlobal("navigator", { clipboard: { writeText } });
    expect(await copyText("https://x/b/SOC/SOC-007")).toBe(true);
    expect(writeText).toHaveBeenCalledWith("https://x/b/SOC/SOC-007");
  });

  it("falls back to copying the selected text inside the open dialog, then gives focus back", async () => {
    vi.stubGlobal("navigator", {});
    document.body.innerHTML = `<div role="dialog"><button id="copy">Copy link</button></div>`;
    const button = document.getElementById("copy")!;
    button.focus();
    let seen: { inDialog: boolean; focused: boolean; selected: string } | null = null;
    doc.execCommand = vi.fn(() => {
      const area = document.activeElement as HTMLTextAreaElement;
      seen = {
        inDialog: !!area.closest("[role=dialog]"),
        focused: area.tagName === "TEXTAREA",
        selected: area.value.slice(area.selectionStart, area.selectionEnd),
      };
      return true;
    });

    expect(await copyText("link")).toBe(true);
    expect(seen).toEqual({ inDialog: true, focused: true, selected: "link" });
    expect(document.querySelector("textarea")).toBeNull(); // cleaned up
    expect(document.activeElement).toBe(button);
  });

  it("says false when the browser refuses both, so the link can be shown instead", async () => {
    vi.stubGlobal("navigator", { clipboard: { writeText: vi.fn().mockRejectedValue(new Error("denied")) } });
    doc.execCommand = () => false;
    expect(await copyText("link")).toBe(false);
  });
});
