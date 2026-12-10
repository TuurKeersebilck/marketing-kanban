import { describe, expect, it } from "vitest";
import { isValidPrefix, suggestPrefix } from "@/services/boards";

describe("suggestPrefix", () => {
  it.each([
    ["Social media", "SM"],
    ["Marketing", "MAR"],
    ["Brand & Design Team", "BDT"],
    ["Événements", "EVE"],
    ["One two three four five six seven", "OTTFFS"],
    ["2026 campaign", "CAM"],
    ["", ""],
  ])("%s gives %s", (name, prefix) => {
    expect(suggestPrefix(name)).toBe(prefix);
  });

  it("only suggests prefixes the server accepts, or nothing", () => {
    for (const name of ["Social media", "Marketing", "Brand & Design Team", "Événements"])
      expect(isValidPrefix(suggestPrefix(name))).toBe(true);
    expect(isValidPrefix("M")).toBe(false);
    expect(isValidPrefix("MK1")).toBe(false);
  });
});
