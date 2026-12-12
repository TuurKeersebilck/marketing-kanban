import { describe, expect, it } from "vitest";
import { ALL, UNASSIGNED, buildLanes, laneChange, lanesOf } from "@/lib/lanes";
import type { Assignee, Ticket } from "@/services/tickets";

const ann: Assignee = { id: "ann", displayName: "Ann", isDisabled: false };
const bob: Assignee = { id: "bob", displayName: "Bob", isDisabled: true };
const ticket = (id: string, assignees: Assignee[], columnId = "todo"): Ticket => ({
  id, boardId: "b1", columnId, number: 1, key: "SOC-001", title: id, description: null, dueDate: null, priority: null, position: "a0",
  isArchived: false, archivedAt: null, completedAt: null, createdBy: { id: "ann", displayName: "Ann" }, createdAt: "", updatedAt: "",
  version: 1, assignees, labels: [], badges: { hasDescription: false, checklistDone: 0, checklistTotal: 0, comments: 0, attachments: 0 },
});
const onBoard = (columnId: string) => columnId !== "backlog";

describe("swimlanes", () => {
  it("makes a lane per person with tickets on the board, by name, then Unassigned", () => {
    const lanes = buildLanes([ticket("1", [bob]), ticket("2", [ann, bob]), ticket("3", []), ticket("4", [{ ...ann, id: "zed", displayName: "Zed" }], "backlog")], onBoard);

    expect(lanes.map((l) => l.name)).toEqual(["Ann", "Bob", "Unassigned"]); // Zed only has a backlog ticket
    expect(lanes.find((l) => l.id === "bob")!.isDisabled).toBe(true);
  });

  it("shows a shared ticket in each assignee's lane and an unassigned one in Unassigned", () => {
    expect(lanesOf(ticket("1", [ann, bob]), true, onBoard)).toEqual(["ann", "bob"]);
    expect(lanesOf(ticket("2", []), true, onBoard)).toEqual([UNASSIGNED]);
    expect(lanesOf(ticket("3", [ann]), false, onBoard)).toEqual([ALL]);
    expect(lanesOf(ticket("4", [ann], "backlog"), true, onBoard)).toEqual([ALL]);
  });

  it("reassigns single-assignee tickets across lanes and refuses shared ones", () => {
    expect(laneChange(ticket("1", [ann]), "ann", "bob")).toEqual({ from: "ann", to: "bob" });
    expect(laneChange(ticket("2", []), UNASSIGNED, "ann")).toEqual({ from: null, to: "ann" });
    expect(laneChange(ticket("3", [ann]), "ann", UNASSIGNED)).toEqual({ from: "ann", to: null });
    expect(laneChange(ticket("4", [ann, bob]), "ann", "bob")).toBe("refused");
    expect(laneChange(ticket("5", [ann, bob]), "ann", "ann")).toBeNull(); // status change within its lane
    expect(laneChange(ticket("6", [ann]), ALL, ALL)).toBeNull();
  });
});
