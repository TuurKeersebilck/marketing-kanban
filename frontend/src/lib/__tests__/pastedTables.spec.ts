import { describe, expect, it } from "vitest";
import { tablesToLines } from "@/lib/pastedTables";

describe("tablesToLines (#239)", () => {
  it("gives every row a paragraph and every cell a line, with bold headers", () => {
    const html = "<p>Before</p><table><thead><tr><th>Data</th><th>Kept for</th></tr></thead><tbody><tr><td>Name</td><td>1 year</td></tr></tbody></table><p>After</p>";
    expect(tablesToLines(html)).toBe(
      "<p>Before</p><div><p><strong>Data</strong><br><strong>Kept for</strong></p><p>Name<br>1 year</p></div><p>After</p>",
    );
  });

  it("reads Word's cells, which hold a paragraph, and skips empty cells and rows", () => {
    const html = '<table><tr><td><p class="MsoNormal">Name</p></td><td><p>&nbsp;</p></td><td><p><b>1</b> year</p></td></tr><tr><td></td><td> </td></tr></table>';
    expect(tablesToLines(html)).toBe("<div><p>Name<br><b>1</b> year</p></div>");
  });

  it("keeps a list or several paragraphs in a cell, in their place", () => {
    const html = "<table><tr><td>Rights</td><td><ul><li>See</li><li>Correct</li></ul></td><td>Mail us</td></tr></table>";
    expect(tablesToLines(html)).toBe("<div><p>Rights</p><div><ul><li>See</li><li>Correct</li></ul></div><p>Mail us</p></div>");
  });

  it("writes out a table inside a table", () => {
    const html = "<table><tr><td><h2>Privacy</h2><table><tr><td>Name</td><td>Email</td></tr></table></td></tr></table>";
    expect(tablesToLines(html)).toBe("<div><div><h2>Privacy</h2><div><p>Name<br>Email</p></div></div></div>");
  });

  it("leaves text without a table exactly as it was", () => {
    const html = '<meta charset="utf-8"><p data-pm-slice="1 1 []">Text</p>';
    expect(tablesToLines(html)).toBe(html);
  });
});
