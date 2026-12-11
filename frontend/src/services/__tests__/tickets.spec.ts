import { beforeEach, describe, expect, it, vi } from "vitest";

const get = vi.hoisted(() => vi.fn());
vi.mock("@/services/api", () => ({ api: { get } }));

import { ARCHIVED_PAGE, ticketService, type Ticket } from "@/services/tickets";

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
