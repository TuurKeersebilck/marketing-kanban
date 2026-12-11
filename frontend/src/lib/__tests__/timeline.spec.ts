import { describe, expect, it } from "vitest";
import type { TicketActivity } from "@/lib/activity";
import { buildTimeline } from "@/lib/timeline";
import type { Comment } from "@/services/comments";

const at = (minute: number) => `2026-12-11T09:${String(minute).padStart(2, "0")}:00Z`;
const change = (id: string, minute: number, type: TicketActivity["type"] = "DescriptionChanged"): TicketActivity => ({
  id, type, actor: { id: "u1", displayName: "Anna" }, oldValue: null, newValue: null, createdAt: at(minute),
});
const comment = (id: string, minute: number): Comment => ({
  id, ticketId: "t1", author: { id: "u1", displayName: "Anna", isDisabled: false }, body: "<p>x</p>", createdAt: at(minute),
  editedAt: null, canEdit: true, canDelete: true,
});
const keys = (entries: ReturnType<typeof buildTimeline>) => entries.map((e) => (e.kind === "fold" ? `+${e.count}` : e.key));

describe("buildTimeline", () => {
  it("mixes comments and changes newest first and leaves out CommentAdded rows", () => {
    const entries = buildTimeline(
      [comment("c2", 30), comment("c1", 10)],
      [change("a-comment", 30, "CommentAdded"), change("a2", 20), change("a-comment1", 10, "CommentAdded"), change("a1", 5, "Created")],
    );

    expect(keys(entries)).toEqual(["c2", "a2", "c1", "a1"]);
  });

  it("keeps the server's order for changes of one edit", () => {
    const entries = buildTimeline([], [change("priority", 10), change("due", 10), change("title", 10)]);

    expect(keys(entries)).toEqual(["priority", "due", "title"]);
  });

  it("folds a long run of changes between comments, and opens it on request", () => {
    const activity = [change("a6", 50), change("a5", 40), change("a4", 30), change("a3", 20), change("a2", 15), change("a1", 5)];
    const folded = buildTimeline([comment("c1", 10)], activity);

    expect(keys(folded)).toEqual(["a6", "a5", "+3", "c1", "a1"]);

    const fold = folded.find((e) => e.kind === "fold")!;
    expect(keys(buildTimeline([comment("c1", 10)], activity, new Set([fold.key])))).toEqual(["a6", "a5", "a4", "a3", "a2", "c1", "a1"]);
  });

  it("orders by instant, not by text (the server's fraction digits vary)", () => {
    const entries = buildTimeline(
      [{ ...comment("c1", 0), createdAt: "2026-12-11T09:00:00.5+00:00" }],
      [{ ...change("a1", 0), createdAt: "2026-12-11T09:00:00.123456+00:00" }],
    );

    expect(keys(entries)).toEqual(["c1", "a1"]);
  });

  it("keeps an opened fold open when a newer change joins the run", () => {
    const activity = [change("a4", 40), change("a3", 30), change("a2", 20), change("a1", 10)];
    const fold = buildTimeline([], activity).find((e) => e.kind === "fold")!;

    const later = buildTimeline([], [change("a5", 50), ...activity], new Set([fold.key]));

    expect(later.some((e) => e.kind === "fold")).toBe(false);
  });

  it("doesn't fold a short run", () => {
    expect(keys(buildTimeline([], [change("a3", 3), change("a2", 2), change("a1", 1)]))).toEqual(["a3", "a2", "a1"]);
  });
});
