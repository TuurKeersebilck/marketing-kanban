import { describe, expect, it } from "vitest";
import { mediaType, previewKind } from "@/lib/attachmentPreview";

const f = (fileName: string, contentType = "application/octet-stream") => ({ fileName, contentType });

describe("attachment previews (#135)", () => {
  it.each([
    [f("chart.png", "image/png"), "image"],
    [f("brief.pdf", "application/pdf"), "pdf"],
    [f("brief.PDF"), "pdf"],
    [f("notes.txt", "text/plain; charset=utf-8"), "text"],
    [f("leads.csv", "application/vnd.ms-excel"), "text"],
    [f("readme.md"), "text"],
    [f("clip.mp4", "video/mp4"), "video"],
    [f("clip.mov"), "video"],
    [f("jingle.mp3", "audio/mpeg"), "audio"],
  ] as const)("%o is shown as %s", (file, kind) => {
    expect(previewKind(file)).toBe(kind);
  });

  it.each([
    f("deck.pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
    f("budget.xlsx"),
    f("logo.svg", "image/svg+xml"),
    f("page.html", "text/html"),
    f("archive.zip", "application/zip"),
    f("no-extension"),
  ])("%o stays a download", (file) => {
    expect(previewKind(file)).toBeNull();
  });

  it("plays media with a type from its own list, never the one the file came with", () => {
    expect(mediaType(f("clip.mov", "video/quicktime"), "video")).toBe("video/mp4");
    expect(mediaType(f("clip.webm", "text/html"), "video")).toBe("video/webm");
    expect(mediaType(f("clip", "video/webm"), "video")).toBe("video/webm");
    expect(mediaType(f("clip", "text/html"), "video")).toBe("video/mp4");
    expect(mediaType(f("song.m4a"), "audio")).toBe("audio/mp4");
  });
});
