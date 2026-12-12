import { describe, expect, it } from "vitest";
import { neighbours } from "@/lib/neighbours";

const column = [{ id: "a" }, { id: "b" }, { id: "c" }];

describe("neighbours", () => {
  it("gives the tickets above and below", () => {
    expect(neighbours(column, "b")).toEqual({ above: "a", below: "c" });
  });
  it("has nothing above the first and nothing below the last", () => {
    expect(neighbours(column, "a")).toEqual({ above: null, below: "b" });
    expect(neighbours(column, "c")).toEqual({ above: "b", below: null });
  });
  it("is empty for a ticket alone or not in the column", () => {
    expect(neighbours([{ id: "a" }], "a")).toEqual({ above: null, below: null });
    expect(neighbours(column, "x")).toEqual({ above: null, below: null });
  });
});
