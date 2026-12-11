import { beforeEach, describe, expect, it, vi } from "vitest";

const get = vi.hoisted(() => vi.fn());
vi.mock("@/services/api", () => ({ api: { get } }));

import { ARCHIVED_MAX_PAGE, ARCHIVED_PAGE, ticketService, type Ticket } from "@/services/tickets";

describe("ticketService.listArchived", () => {
  beforeEach(() => get.mockReset().mockResolvedValue({ data: [] }));

  it("asks for the first page, newest first", async () => {
    await ticketService.listArchived("b1");
    expect(get).toHaveBeenCalledWith("/boards/b1/tickets", { params: { archived: true, limit: ARCHIVED_PAGE } });
  });

  it("asks for the page after the last row shown, by its archive time and number", async () => {
    const last = { number: 31, archivedAt: "2026-12-01T09:31:00.123456+00:00" } as Ticket;
    await ticketService.listArchived("b1", { after: last });
    expect(get).toHaveBeenCalledWith("/boards/b1/tickets", {
      params: { archived: true, limit: ARCHIVED_PAGE, beforeArchivedAt: last.archivedAt, beforeNumber: 31 },
    });
  });

  it("asks for as many as are shown on a reload", async () => {
    await ticketService.listArchived("b1", { limit: 300 });
    expect(get).toHaveBeenCalledWith("/boards/b1/tickets", { params: { archived: true, limit: 300 } });
  });
});

describe("ticketService.listArchivedUpTo (a reload of what is shown)", () => {
  const rows = (from: number, n: number) =>
    Array.from({ length: n }, (_, i) => ({ id: `t${from + i}`, number: from + i, archivedAt: `2026-12-01T09:00:00.${String(from + i).padStart(6, "0")}Z` }) as Ticket);
  beforeEach(() => get.mockReset());

  it("asks for exactly the rows shown, not a whole number of pages", async () => {
    get.mockResolvedValue({ data: rows(1, 101) });
    const { tickets, more } = await ticketService.listArchivedUpTo("b1", 101);
    expect(get).toHaveBeenCalledWith("/boards/b1/tickets", { params: { archived: true, limit: 101 } });
    expect(tickets).toHaveLength(101);
    expect(more).toBe(true);
  });

  it("keeps more than the server's maximum by asking several times", async () => {
    get.mockResolvedValueOnce({ data: rows(1, ARCHIVED_MAX_PAGE) }).mockResolvedValueOnce({ data: rows(501, 100) });
    const { tickets, more } = await ticketService.listArchivedUpTo("b1", 600);
    expect(get).toHaveBeenCalledTimes(2);
    expect(get.mock.calls[1]![1].params).toMatchObject({ limit: 100, beforeNumber: 500 });
    expect(tickets).toHaveLength(600);
    expect(more).toBe(true);
  });

  it("stops when the archive runs out, and says there is no more", async () => {
    get.mockResolvedValue({ data: rows(1, 40) });
    const { tickets, more } = await ticketService.listArchivedUpTo("b1", 0);
    expect(get).toHaveBeenCalledWith("/boards/b1/tickets", { params: { archived: true, limit: ARCHIVED_PAGE } });
    expect(tickets).toHaveLength(40);
    expect(more).toBe(false);
  });
});
