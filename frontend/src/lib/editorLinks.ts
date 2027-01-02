import type { Editor } from "@tiptap/core";
import type { Mark, Node } from "@tiptap/pm/model";
import { type EditorState, Plugin, PluginKey, type Transaction } from "@tiptap/pm/state";
import type { Mappable, Step } from "@tiptap/pm/transform";
import { Extension } from "@tiptap/vue-3";

type View = Editor["view"];

/** Links in every text editor (#286). The same attributes the server sets, so its copy and ours agree (security#Rich text). */
export const LINK_OPTIONS = {
  // openLinkOnClick does it: Tiptap's own way gives the opened page access to our tab (no noopener).
  openOnClick: false,
  autolink: true,
  defaultProtocol: "https",
  protocols: ["mailto"],
  HTMLAttributes: { rel: "noopener noreferrer", target: "_blank", class: null },
};

const OPENS = /^(https?|mailto):$/;

/** In the editor a link can still say something else than it opens, until the text is left: see `finishLinks`. */
function hrefAt(view: View, link: HTMLAnchorElement): string {
  const pos = view.posAtDOM(link, 0);
  finishLinks(view);
  const mark = view.state.doc.nodeAt(pos)?.marks.find((m) => m.type.name === "link");
  return mark ? String(mark.attrs.href) : link.href;
}

/**
 * ProseMirror's `handleClick`: in an editor the browser only puts the cursor in a link, so open it here, in a new
 * tab. Read-only text is left to the browser, or it would open twice.
 */
export function openLinkOnClick(view: View, _pos: number, event: MouseEvent): boolean {
  if (!view.editable || event.button !== 0) return false;
  const link = (event.target as Element | null)?.closest<HTMLAnchorElement>("a[href]");
  if (!link || !OPENS.test(link.protocol)) return false;
  // A link of our own, not window.open: that leaves an empty tab behind for an email address.
  const go = document.createElement("a");
  go.href = hrefAt(view, link);
  go.target = "_blank";
  go.rel = "noopener noreferrer";
  go.click();
  return true;
}

interface Range {
  from: number;
  to: number;
}
interface Link extends Range {
  text: string;
  mark: Mark;
}
interface Typed {
  /** What was typed since the text was last left: an address in it isn't a link yet. */
  ranges: Range[];
  /** The text as it was then. Links that are still the same are left alone. */
  settled: Node;
  /** Links that showed their own address, and how: by what they open. Any other link has words (or an address) someone chose. */
  shown: Map<string, string>;
}
const typed = new PluginKey<Typed>("typed");
/** Says itself that it is a web address, unlike `example.com`: that could be a file's name, as in `spring.zip`. */
const WEB = /^(https?:\/\/|www\.)/i;
const isMail = (href: string) => /^mailto:/i.test(href);
const bare = (address: string) => address.replace(/^(https?:\/\/|mailto:)/i, "").replace(/\/$/, "");

/** Every link in the text. One with a bold part is several text nodes, but one link. */
function linksIn(doc: Node): Link[] {
  const found: Link[] = [];
  doc.descendants((node, pos) => {
    const mark = node.isText && node.marks.find((m) => m.type.name === "link");
    if (!mark) return;
    const last = found.at(-1);
    if (last?.to === pos && last.mark.eq(mark)) {
      last.to += node.nodeSize;
      last.text += node.text;
    } else found.push({ from: pos, to: pos + node.nodeSize, mark, text: node.text! });
  });
  return found;
}
const hrefOf = (link: { mark: Mark }) => String(link.mark.attrs.href);
const showing = (doc: Node) => linksIn(doc).filter((l) => bare(l.text) === bare(hrefOf(l))).map((l) => [hrefOf(l), l.text] as const);

/** The text from here to the next space. An image, a mention or a new line counts as one. */
function wordAt(doc: Node, pos: number): string {
  const { parent, parentOffset } = doc.resolve(pos);
  return /^\S*/.exec(parent.textBetween(parentOffset, parent.content.size, undefined, " "))![0];
}

/**
 * The link Tiptap would make of the address between these two, if it is one. Tried out on a copy, by typing the space it
 * waits for: so the same addresses count. Without what stands behind it, like a bracket, a quote or a full stop: with
 * those Tiptap often sees no address at all.
 */
function addressIn(state: EditorState, start: number, end: number): (Range & { mark: Mark }) | null {
  const clean = state.apply(state.tr.removeMark(start, end, state.schema.marks.link!));
  const closing = [...(/[^\p{L}\p{N}/]*$/u.exec(state.doc.textBetween(start, end, undefined, " "))![0])];
  // As much of it as is an address: a bracket can be part of one.
  for (let stop = end; stop > start; stop -= closing.pop()!.length) {
    let found: (Range & { mark: Mark }) | null = null;
    const tried = clean.applyTransaction(clean.tr.insertText(" ", stop).insertText(" ", start)).state.doc;
    tried.nodesBetween(start + 1, stop + 1, (node, pos) => {
      const mark = node.isText && node.marks.find((m) => m.type.name === "link");
      if (mark) found = { from: found?.from ?? Math.max(pos - 1, start), to: Math.min(pos - 1 + node.nodeSize, stop), mark };
    });
    if (found || !closing.length) return found;
  }
  return null;
}

/** Not typing: a link made or removed with the button, text put in by the app, undo. What someone took away must not come back. */
const notTyped = (tr: Transaction) => ["preventAutolink", "preventUpdate", "history$"].some((m) => tr.getMeta(m));
/** A range grows with what is typed right behind it. */
const mapped = (ranges: Range[], map: Mappable) =>
  ranges.map(({ from, to }) => ({ from: map.map(from, -1), to: map.map(to) })).filter(({ from, to }) => from < to);
/** What a link button or undo did nothing to: an address typed there still has to become a link. */
function untouched(ranges: Range[], tr: Transaction): Range[] {
  for (const step of tr.steps as (Step & Partial<Range>)[]) {
    const { from, to } = step;
    if (from !== undefined && to !== undefined)
      ranges = ranges.flatMap((r) => (from <= r.to && r.to <= to ? [] : [{ from: to < r.to ? Math.max(r.from, to) : r.from, to: r.to }]));
    ranges = mapped(ranges, step.getMap());
  }
  return ranges;
}
/** With what this put in right before the cursor. Ranges that touch are one, so there are as many as places someone typed. */
function withTyped(ranges: Range[], tr: Transaction): Range[] {
  const all = mapped(ranges, tr.mapping);
  const end = tr.selection.from;
  if (tr.selection.empty)
    tr.mapping.maps.forEach((map, i) => {
      const rest = tr.mapping.slice(i + 1);
      map.forEach((_oldFrom, _oldTo, newFrom, newTo) => {
        const from = rest.map(newFrom, -1);
        if (rest.map(newTo) === end && from < end) all.push({ from, to: end });
      });
    });
  return all
    .sort((a, b) => a.from - b.from)
    .reduce<Range[]>((merged, r) => {
      const last = merged.at(-1);
      if (last && r.from <= last.to) last.to = Math.max(last.to, r.to);
      else merged.push({ ...r });
      return merged;
    }, []);
}

/** Remembers what `finishLinks` needs: what was typed, and which links showed their own address. Changes nothing itself. */
export const TypedLinks = Extension.create({
  name: "typedLinks",
  addProseMirrorPlugins: () => [
    new Plugin<Typed>({
      key: typed,
      state: {
        init: (_, { doc }) => ({ ranges: [], settled: doc, shown: new Map(showing(doc)) }),
        apply(tr, was) {
          if (tr.getMeta(typed) || (tr.docChanged && tr.getMeta("preventUpdate"))) return { ranges: [], settled: tr.doc, shown: new Map(showing(tr.doc)) };
          if (!tr.docChanged) return was;
          const shown = new Map([...was.shown, ...showing(tr.before)]);
          return { ...was, shown, ranges: notTyped(tr) ? untouched(was.ranges, tr) : withTyped(was.ranges, tr) };
        },
      },
    }),
  ],
});

/**
 * Puts the links right when the text is done: on leaving it, before posting, and before a link in it is opened (#286, #292).
 * - An address that was typed and isn't a link yet becomes one.
 * - A link that showed its own address and was typed on in, or changed, opens what it says now. What was typed behind it
 *   isn't part of it. Other words typed over it are a name for the page: they keep the link.
 * - Any other link is never touched: a shortened address, a tracking link, a name.
 */
export function finishLinks(view: Pick<View, "state" | "dispatch">) {
  const { state } = view;
  const { ranges, settled, shown } = typed.getState(state)!;
  if (!ranges.length && state.doc.eq(settled)) return;
  const type = state.schema.marks.link!;
  const tr = state.tr;
  const key = (doc: Node, l: Link) => JSON.stringify([hrefOf(l), l.text, wordAt(doc, l.from)]);
  const same = new Set(linksIn(settled).map((l) => key(settled, l)));
  const links = linksIn(state.doc);
  links.forEach((link, i) => {
    const href = hrefOf(link);
    const was = shown.get(href);
    if (was === undefined || same.has(key(state.doc, link))) return;
    // Up to the next space, or the next link when it follows at once.
    const end = Math.min(link.from + wordAt(state.doc, link.from).length, links[i + 1]?.from ?? Infinity);
    const address = addressIn(state, link.from, end);
    const text = address && state.doc.textBetween(address.from, address.to);
    const wasBare = !WEB.test(was) && !isMail(href);
    if (address?.from === link.from && (WEB.test(text!) || isMail(hrefOf(address)) || wasBare))
      tr.removeMark(link.from, Math.max(link.to, end), type).addMark(address.from, address.to, address.mark);
    else if (link.text.startsWith(was)) tr.removeMark(link.from + was.length, link.to, type);
    else if (WEB.test(link.text)) tr.removeMark(link.from, link.to, type); // half an address, and not the one it opens
  });
  for (const { from, to } of ranges) {
    const { parent, parentOffset } = state.doc.resolve(to);
    if (!parent.isTextblock || wordAt(state.doc, to)) continue; // in the middle of a word
    const word = /\S*$/.exec(parent.textBetween(0, parentOffset, undefined, " "))![0];
    const address = addressIn(state, to - word.length + /^[^\p{L}\p{N}]*/u.exec(word)![0].length, to);
    // Only when some of the address itself was typed: a full stop behind a link someone removed doesn't bring it back.
    if (!address || address.to <= from || state.doc.rangeHasMark(address.from, address.to, type)) continue;
    tr.addMark(address.from, address.to, address.mark);
  }
  view.dispatch(tr.setMeta(typed, true).setMeta("preventAutolink", true));
}
