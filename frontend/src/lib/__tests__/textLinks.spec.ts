import { describe, expect, it } from "vitest";
import { textWithLinks } from "@/lib/textLinks";

/** Links as [what it shows](what it opens). */
const show = (text: string) => textWithLinks(text).map((p) => (p.href ? `[${p.text}](${p.href})` : p.text)).join("");

describe("addresses in plain text (#291)", () => {
  it.each([
    ["Just words", "Just words"],
    ["", ""],
    ["https://example.com/", "[example.com](https://example.com/)"],
    ["Plan: https://example.com/a?b=1&c=2#d and www.example.com/x", "Plan: [example.com/a?b=1&c=2#d](https://example.com/a?b=1&c=2#d) and [www.example.com/x](https://www.example.com/x)"],
    ["HTTP://Example.com", "[Example.com](HTTP://Example.com)"],
    // The sentence around it isn't part of it, a bracket of its own is.
    ["See (https://example.com/a), or https://example.com/b.", "See ([example.com/a](https://example.com/a)), or [example.com/b](https://example.com/b)."],
    ["https://example.com/Plan_(2027)", "[example.com/Plan_(2027)](https://example.com/Plan_(2027))"],
    ["“https://example.com/a”!", "“[example.com/a](https://example.com/a)”!"],
    // Not addresses, or not ones to open.
    ["https:// www. awww.example.com example.com plan.pdf", "https:// www. awww.example.com example.com plan.pdf"],
    ["docs.www.example.com info@www.example.com a/www.example.com my-www.example.com", "docs.www.example.com info@www.example.com a/www.example.com my-www.example.com"],
    ["javascript:alert(1) data:text/html,x", "javascript:alert(1) data:text/html,x"],
    ["https://bank.example@other.example/login", "https://bank.example@other.example/login"],
  ])("%s", (text, expected) => expect(show(text)).toBe(expected));

  it("keeps markup as text, outside the address too", () => {
    expect(textWithLinks('<img src=x onerror="a()">https://example.com/"onclick="b()')).toEqual([
      { text: '<img src=x onerror="a()">' },
      { text: "example.com", href: "https://example.com/" },
      { text: '"onclick="b()' },
    ]);
  });

  it("shows a long address shortened, but always the whole site", () => {
    const [doc] = textWithLinks(`https://docs.example.com/document/d/${"x".repeat(80)}/edit`);
    expect(doc!.text).toBe(`docs.example.com/document/d/${"x".repeat(11)}…`);
    expect(doc!.href).toHaveLength("https://docs.example.com/document/d/".length + 85);
    expect(textWithLinks(`https://example.com/${"🎉".repeat(40)}`)[0]!.text).toBe(`example.com/${"🎉".repeat(27)}…`);
    const site = `${"long-".repeat(12)}name.example.com`;
    expect(textWithLinks(`https://${site}/page`)[0]!.text).toBe(`${site}…`);
  });
});
