const BLOCKS = "address,article,aside,blockquote,div,dl,h1,h2,h3,h4,h5,h6,hr,ol,p,pre,section,table,ul";

/** The cell's content when it is one line of text (Word puts that in a paragraph); null when there is more in it. */
function oneLine(cell: Element): Node[] | null {
  if (!cell.querySelector(BLOCKS)) return [...cell.childNodes];
  const only = cell.children.length === 1 ? cell.children[0]! : null;
  if (!only?.matches("p, div") || only.querySelector(BLOCKS) || cell.textContent?.trim() !== only.textContent?.trim()) return null;
  return [...only.childNodes];
}

/**
 * Pasted HTML with its tables written out as text (#239): a paragraph per row, a line per cell, headers in bold. The
 * editor has no tables, and would otherwise run the cells together ("NameEmail").
 */
export function tablesToLines(html: string): string {
  if (!/<table/i.test(html)) return html;
  const doc = new DOMParser().parseFromString(html, "text/html");
  // The inner ones first: a cell then holds the lines of a table that was in it.
  for (const table of [...doc.querySelectorAll("table")].reverse()) {
    const lines = doc.createElement("div");
    if (table.caption?.textContent?.trim()) {
      const caption = doc.createElement("p");
      caption.append(...table.caption.childNodes);
      lines.append(caption);
    }
    for (const row of [...table.rows]) {
      let paragraph: HTMLElement | null = null;
      for (const cell of [...row.cells]) {
        if (!cell.textContent?.trim()) continue;
        const line = oneLine(cell);
        if (!line) {
          const block = doc.createElement("div");
          block.append(...cell.childNodes);
          lines.append(block);
          paragraph = null;
          continue;
        }
        if (paragraph) paragraph.append(doc.createElement("br"));
        else lines.append((paragraph = doc.createElement("p")));
        const target = cell.tagName === "TH" ? paragraph.appendChild(doc.createElement("strong")) : paragraph;
        target.append(...line);
      }
    }
    table.replaceWith(lines);
  }
  return doc.body.innerHTML;
}
