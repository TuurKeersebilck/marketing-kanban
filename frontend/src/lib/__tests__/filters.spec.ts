import { describe, expect, it } from "vitest";
import {
  NO_FILTERS,
  activeFilterCount,
  endOfWeek,
  filtersFromText,
  filtersToQuery,
  filtersToText,
  parseFilters,
  pruneFilters,
  sameChoices,
  sameFilters,
  ticketMatcher,
  toggleFilter,
  type Filters,
} from "@/lib/filters";
import type { Ticket } from "@/services/tickets";

const ticket = (over: Partial<Ticket> = {}): Ticket => ({
  id: "t", boardId: "b1", columnId: "todo", number: 1, key: "SOC-001", title: "t", description: null, dueDate: null, priority: null,
  position: "a0", isArchived: false, archivedAt: null, completedAt: null, createdBy: { id: "ann", displayName: "Ann" }, createdAt: "", updatedAt: "",
  version: 1, assignees: [], labels: [], badges: { hasDescription: false, checklistDone: 0, checklistTotal: 0, comments: 0, attachments: 0 }, ...over,
});
const ann = { id: "ann", displayName: "Ann", isDisabled: false };
const bob = { id: "bob", displayName: "Bob", isDisabled: false };
const video = { id: "video", name: "Video", color: "Red" as const };
const blog = { id: "blog", name: "Blog", color: "Green" as const };

// Wednesday 2026-12-09, noon in Brussels.
const ctx = { userId: "ann", timeZone: "Europe/Brussels", isDone: (c: string) => c === "done", now: new Date("2026-12-09T11:00:00Z") };
const f = (over: Partial<Filters>): Filters => ({ ...NO_FILTERS, ...over });
const keep = (filters: Filters, tickets: Ticket[]) => tickets.filter(ticketMatcher(filters, ctx)).map((t) => t.id);

describe("board filters", () => {
  it("lets everything through without filters", () => {
    expect(keep(NO_FILTERS, [ticket({ id: "1" }), ticket({ id: "2", priority: "High" })])).toEqual(["1", "2"]);
  });

  it("assigned to me, someone else, or nobody: choices widen", () => {
    const tickets = [ticket({ id: "mine", assignees: [ann] }), ticket({ id: "bobs", assignees: [bob] }), ticket({ id: "shared", assignees: [bob, ann] }), ticket({ id: "nobody" })];

    expect(keep(f({ assignee: ["me"] }), tickets)).toEqual(["mine", "shared"]);
    expect(keep(f({ assignee: ["bob"] }), tickets)).toEqual(["bobs", "shared"]);
    expect(keep(f({ assignee: ["none"] }), tickets)).toEqual(["nobody"]);
    expect(keep(f({ assignee: ["me", "none"] }), tickets)).toEqual(["mine", "shared", "nobody"]);
  });

  it("'me' is whoever looks, so a shared link shows each person their own", () => {
    const tickets = [ticket({ id: "mine", assignees: [ann] }), ticket({ id: "bobs", assignees: [bob] })];

    expect(tickets.filter(ticketMatcher(f({ assignee: ["me"] }), { ...ctx, userId: "bob" })).map((t) => t.id)).toEqual(["bobs"]);
  });

  it("labels and priorities, including no priority", () => {
    const tickets = [ticket({ id: "v", labels: [video], priority: "High" }), ticket({ id: "b", labels: [blog] }), ticket({ id: "vb", labels: [video, blog], priority: "Low" })];

    expect(keep(f({ label: ["video"] }), tickets)).toEqual(["v", "vb"]);
    expect(keep(f({ priority: ["High", "none"] }), tickets)).toEqual(["v", "b"]);
  });

  it("different filters narrow", () => {
    const tickets = [ticket({ id: "1", assignees: [ann], labels: [video] }), ticket({ id: "2", assignees: [ann] }), ticket({ id: "3", labels: [video] })];

    expect(keep(f({ assignee: ["me"], label: ["video"] }), tickets)).toEqual(["1"]);
  });

  it("due: overdue (never in Done), this week through Sunday, no date", () => {
    const tickets = [
      ticket({ id: "yesterday", dueDate: "2026-12-08" }),
      ticket({ id: "done-late", dueDate: "2026-12-01", columnId: "done" }),
      ticket({ id: "today", dueDate: "2026-12-09" }),
      ticket({ id: "sunday", dueDate: "2026-12-13" }),
      ticket({ id: "monday", dueDate: "2026-12-14" }),
      ticket({ id: "none" }),
    ];

    expect(keep(f({ due: ["overdue"] }), tickets)).toEqual(["yesterday"]);
    expect(keep(f({ due: ["week"] }), tickets)).toEqual(["today", "sunday"]);
    expect(keep(f({ due: ["none"] }), tickets)).toEqual(["none"]);
    expect(keep(f({ due: ["overdue", "week"] }), tickets)).toEqual(["yesterday", "today", "sunday"]);
  });

  it("a week ends on Sunday, and on a Sunday that is today", () => {
    expect(endOfWeek("2026-12-07")).toBe("2026-12-13"); // Monday
    expect(endOfWeek("2026-12-13")).toBe("2026-12-13"); // Sunday
    expect(endOfWeek("2026-12-31")).toBe("2027-01-03"); // over the year end
  });

  it("round-trips through the address, keeping other query keys", () => {
    const filters = f({ assignee: ["me", "none"], label: ["video"], priority: ["Urgent", "none"], due: ["overdue", "week"] });

    const query = filtersToQuery(filters, { other: "x", label: "old" });
    expect(query).toEqual({ other: "x", assignee: "me,none", label: "video", priority: "Urgent,none", due: "overdue,week" });
    expect(parseFilters(query as Record<string, string>)).toEqual(filters);
    expect(filtersToQuery(NO_FILTERS, query as Record<string, string>)).toEqual({ other: "x" });
  });

  it("ignores what can't mean anything and reads repeated keys", () => {
    const parsed = parseFilters({ priority: "High,Huge,high", due: "later,week", label: ["a", "b,a"], assignee: ",, " });

    expect(parsed).toEqual(f({ priority: ["High"], due: ["week"], label: ["a", "b"] }));
  });

  it("drops a deleted label and someone no longer here, once the lists are loaded; my id becomes me", () => {
    const shared = f({ assignee: ["ann", "gone", "bob", "none"], label: ["video", "deleted"] });
    const known = { labelIds: new Set(["video"]), personIds: new Set(["ann", "bob"]), userId: "ann" };

    expect(pruneFilters(shared, known)).toEqual(f({ assignee: ["me", "bob", "none"], label: ["video"] }));
    expect(pruneFilters(f({ assignee: ["me", "ann"] }), known).assignee).toEqual(["me"]);
    // Not loaded yet (or failed): keep everything rather than drop a real choice.
    expect(pruneFilters(shared, { labelIds: null, personIds: null, userId: "x" })).toEqual(shared);
  });

  it("boards: only where a page lets you choose them (#256)", () => {
    const tickets = [ticket({ id: "1" }), ticket({ id: "2", boardId: "b2" }), ticket({ id: "3", boardId: "b3" })];
    const chosen = parseFilters({ board: "b1,b3,gone" });
    expect(keep(chosen, tickets)).toEqual(["1", "3"]);
    expect(filtersToQuery(f({ board: ["b1", "b3"] }), {})).toEqual({ board: "b1,b3" });

    const known = { labelIds: null, personIds: null, userId: "ann" };
    expect(pruneFilters(chosen, { ...known, boardIds: null }).board).toEqual(["b1", "b3", "gone"]); // not loaded yet
    expect(pruneFilters(chosen, { ...known, boardIds: new Set(["b1", "b2", "b3"]) }).board).toEqual(["b1", "b3"]);
    expect(pruneFilters(chosen, known).board).toEqual([]); // a board's own page: it would hide everything
  });

  it("uses the given today, so a board left open moves on", () => {
    const due = [ticket({ id: "monday", dueDate: "2026-12-14" })];
    const week = f({ due: ["week"] });

    expect(due.filter(ticketMatcher(week, { ...ctx, today: "2026-12-13" })).length).toBe(0); // Sunday: week ends today
    expect(due.filter(ticketMatcher(week, { ...ctx, today: "2026-12-14" })).length).toBe(1);
  });

  it("compares choices in order", () => {
    expect(sameFilters(f({ label: ["a", "b"] }), f({ label: ["a", "b"] }))).toBe(true);
    expect(sameFilters(f({ label: ["a", "b"] }), f({ label: ["b", "a"] }))).toBe(false);
    expect(sameFilters(f({ label: ["a"] }), f({ due: ["week"] }))).toBe(false);
  });

  it("toggles and counts", () => {
    let filters = toggleFilter(NO_FILTERS, "label", "video", true);
    filters = toggleFilter(filters, "label", "video", true); // twice on is once
    filters = toggleFilter(filters, "due", "week", true);
    expect(activeFilterCount(filters)).toBe(2);
    expect(toggleFilter(filters, "label", "video", false).label).toEqual([]);
  });

  it("searches title and key at once, the server's ids add description matches", () => {
    const tickets = [
      ticket({ id: "1", key: "SOC-012", title: "Launch video" }),
      ticket({ id: "2", key: "SOC-002", title: "Newsletter" }),
      ticket({ id: "3", key: "SOC-120", title: "Retro" }),
    ];
    expect(keep(f({ q: "LAUNCH" }), tickets)).toEqual(["1"]);
    for (const q of ["SOC-12", "soc12", "12", "soc-0012"]) expect(keep(f({ q }), tickets)).toEqual(["1"]);
    expect(keep(f({ q: "web-12" }), tickets)).toEqual([]); // another board's prefix
    expect(keep(f({ q: "l" }), tickets)).toEqual(["1", "2", "3"]); // one letter: no search, like the server
    expect(keep(f({ q: "2" }), tickets)).toEqual(["2"]); // a bare number is a key
    const withServer = tickets.filter(ticketMatcher(f({ q: "photos" }), { ...ctx, searchIds: new Set(["2"]) })).map((t) => t.id);
    expect(withServer).toEqual(["2"]);
  });

  it("keeps the search text in the address and counts it as one filter", () => {
    const filters = parseFilters({ q: "  launch  ", label: "video" });
    expect(filters.q).toBe("launch");
    expect(activeFilterCount(filters)).toBe(2);
    expect(filtersToQuery(filters)).toEqual({ label: "video", q: "launch" });
    expect(filtersToQuery({ ...filters, q: "" }, { q: "old" })).toEqual({ label: "video" });
    expect(parseFilters({ q: "x".repeat(150) }).q).toHaveLength(100);
    expect(sameFilters(filters, { ...filters, q: "other" })).toBe(false);
  });
});

describe("saved filters (#261)", () => {
  it("come back as they were kept", () => {
    const filters: Filters = { assignee: ["me", "none", "p1"], board: [], label: ["l1", "l2"], priority: ["High", "none"], due: ["week"], q: "50% off & more, é🚀 = +1" };
    const text = filtersToText(filters);
    expect(text).toMatch(/^[!-~]+$/);
    expect(filtersFromText(text)).toEqual(filters);
    expect(filtersToText({ ...NO_FILTERS, board: ["b1"] })).toBe("");
  });

  it("are the same in another order, and not with one more or one less", () => {
    const a: Filters = { ...NO_FILTERS, label: ["l1", "l2"], q: "x" };
    expect(sameChoices(a, { ...a, label: ["l2", "l1"] })).toBe(true);
    expect(sameChoices(a, { ...a, label: ["l1"] })).toBe(false);
    expect(sameChoices(a, { ...a, label: ["l1", "l3"] })).toBe(false);
    expect(sameChoices(a, { ...a, q: "y" })).toBe(false);
  });
});
