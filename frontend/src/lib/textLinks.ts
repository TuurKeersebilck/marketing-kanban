/** A piece of plain text; with `href` it is an address to open. */
export interface TextPart {
  text: string;
  href?: string;
}

/** From `https://`, `http://` or `www.` up to the next space. Not a `www.` inside another address, like `docs.www.example.com`. */
const ADDRESS = /(?:(?<![\p{L}\p{N}])https?:\/\/|(?<![\p{L}\p{N}.@/_-])www\.)[^\s<>"]+/giu;
const OPENS: Record<string, string> = { ")": "(", "]": "[", "}": "{" };
const MAX_SHOWN = 40; // fits on a phone

/** Without the full stop or bracket of the sentence around it. A bracket that was opened in the address is part of it. */
function withoutSentence(address: string): string {
  for (;;) {
    const last = address.at(-1);
    if (!last) return address;
    const opens = OPENS[last];
    const loose = opens ? address.split(last).length > address.split(opens).length : /[.,;:!?'’”»…]/u.test(last);
    if (!loose) return address;
    address = address.slice(0, -1);
  }
}

function hrefOf(address: string): string | null {
  const href = /^www\./i.test(address) ? `https://${address}` : address;
  try {
    const url = new URL(href);
    // "https://bank.example@other.example" opens the second one: not a link, so nobody is misled.
    return url.username || url.password ? null : href;
  } catch {
    return null;
  }
}

/** As short as it can be and still say where it goes: the site always shows. */
function shown(address: string): string {
  const text = address.replace(/^https?:\/\//i, "").replace(/\/$/, "");
  const site = text.split(/[/?#]/, 1)[0]!.length;
  const max = Math.max(MAX_SHOWN, site + 1);
  const characters = [...text]; // whole ones: an emoji isn't cut in half
  return characters.length > max ? `${characters.slice(0, max - 1).join("")}…` : text;
}

/** Plain text with its addresses as links (#291). Parts, not HTML: whoever shows them never has to trust the text. */
export function textWithLinks(text: string): TextPart[] {
  const parts: TextPart[] = [];
  let done = 0;
  for (const found of text.matchAll(ADDRESS)) {
    const address = withoutSentence(found[0]);
    const href = hrefOf(address);
    if (!href) continue;
    if (found.index > done) parts.push({ text: text.slice(done, found.index) });
    parts.push({ text: shown(address), href });
    done = found.index + address.length;
  }
  if (done < text.length) parts.push({ text: text.slice(done) });
  return parts;
}
