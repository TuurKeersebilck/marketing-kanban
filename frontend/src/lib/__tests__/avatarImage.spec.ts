import { describe, expect, it } from "vitest";
import { centreSquare } from "@/lib/avatarImage";

describe("centreSquare", () => {
  it("takes the middle of a landscape image", () => {
    expect(centreSquare(4000, 3000)).toEqual({ x: 500, y: 0, side: 3000 });
  });

  it("takes the middle of a portrait image", () => {
    expect(centreSquare(1080, 1920)).toEqual({ x: 0, y: 420, side: 1080 });
  });

  it("keeps a square image whole, and rounds odd margins down", () => {
    expect(centreSquare(300, 300)).toEqual({ x: 0, y: 0, side: 300 });
    expect(centreSquare(301, 300)).toEqual({ x: 0, y: 0, side: 300 });
  });
});
