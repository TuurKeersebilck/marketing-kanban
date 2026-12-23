import { describe, expect, it } from "vitest";
import { formatNumber, parseNumber } from "@/lib/ticketFields";

describe("parseNumber (#197)", () => {
  it.each([
    ["1000", "1000"], ["1250.5", "1250.5"], ["1250,50", "1250.5"], ["0", "0"], ["-0", "0"], ["-12,5", "-12.5"], ["\u221212", "-12"], [",5", "0.5"], ["007", "7"], ["3.00", "3"],
    // thousands, the way different languages write them
    ["1,250.50", "1250.5"], ["1.250,50", "1250.5"], ["1.250", "1250"], ["1,250", "1250"], ["1.250.000", "1250000"], ["1 250,5", "1250.5"], ["1\u202f250", "1250"], ["1\u2019250.5", "1250.5"],
    ["999999999999.99", "999999999999.99"],
  ])("reads %j as %s", (typed, stored) => expect(parseNumber(typed)).toBe(stored));

  it.each(["", "-", ".", "abc", "12abc", "1e3", "0.125", "1.2345", "12,34,56", "1.250.5", "1,250,50.5", "1250.555", "1000000000000", "--1", "€ 5"])(
    "refuses %j", (typed) => expect(parseNumber(typed)).toBeNull());

  it.each([undefined, "en", "nl-BE", "fr", "de-CH", "hi-IN", "sv", "ar", "pl", "pt-PT"])("reads back what it shows (%s)", (language) => {
    for (const n of ["0", "12.05", "1250.5", "-1234567", "999999999999.99"]) expect(parseNumber(formatNumber(n, language))).toBe(n);
  });
});
