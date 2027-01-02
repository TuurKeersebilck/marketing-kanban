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

/**
 * ProseMirror's `handleClick`: in an editor the browser only puts the cursor in a link, so open it here, in a new
 * tab. Read-only text is left to the browser, or it would open twice.
 */
export function openLinkOnClick(view: Pick<View, "editable">, _pos: number, event: MouseEvent): boolean {
  if (!view.editable || event.button !== 0) return false;
  const link = (event.target as Element | null)?.closest<HTMLAnchorElement>("a[href]");
  if (!link || !/^(https?|mailto):$/.test(link.protocol)) return false;
  // A link of our own, not window.open: that leaves an empty tab behind for an email address.
  const go = document.createElement("a");
  go.href = link.href;
  go.target = "_blank";
  go.rel = "noopener noreferrer";
  go.click();
  return true;
}

interface LinkRange {
  from: number;
  to: number;
  text: string;
  /** The text is the address itself, not words someone chose for it. */
  isAddress: boolean;
}

interface Typed {
  /** What was typed and not looked at yet: an address that ends there isn't a link yet. */
  ranges: { from: number; to: number }[];
  /** Where a link starts whose address was typed over. What is typed there can be an address again, or a name for the page. */
  over: { at: number; wasBare: boolean }[];
}
const NOTHING: Typed = { ranges: [], over: [] };
const typed = new PluginKey<Typed>("typed");
/** Says itself that it is a web address, unlike `example.com`: that could be a file's name, as in `spring.zip`. */
const WEB = /^(https?:\/\/|www\.)/i;
/** Not typing: a link made or removed with the button, text put in by the app, undo. What someone took away must not come back. */
const notTyped = (tr: Transaction) => ["preventAutolink", "preventUpdate", "history$"].some((m) => tr.getMeta(m));
/** What a link button or undo did nothing to: an address typed there still has to become a link. */
const untouched = (was: Typed, tr: Transaction): Typed => {
  let { ranges, over } = was;
  for (const step of tr.steps as (Step & { from?: number; to?: number })[]) {
    const { from, to } = step;
    if (from !== undefined && to !== undefined) {
      ranges = ranges.flatMap((r) => (from <= r.to && r.to <= to ? [] : [{ from: to < r.to ? Math.max(r.from, to) : r.from, to: r.to }]));
      over = over.filter(({ at }) => at < from || at > to);
    }
    ({ ranges, over } = mapped({ ranges, over }, step.getMap()));
  }
  return { ranges, over };
};
/** A range grows with what is typed right behind it. */
const mapped = ({ ranges, over }: Typed, map: Mappable): Typed => ({
  ranges: ranges.map(({ from, to }) => ({ from: map.map(from, -1), to: map.map(to) })),
  over: over.map(({ at, wasBare }) => ({ at: map.map(at, -1), wasBare })),
});
/** What this put in right before the cursor. */
function typedIn(tr: Transaction): Typed["ranges"] {
  let from = tr.selection.from;
  if (!tr.selection.empty) return [];
  tr.mapping.maps.forEach((map, i) => {
    const rest = tr.mapping.slice(i + 1);
    map.forEach((_oldFrom, _oldTo, newFrom, newTo) => {
      if (rest.map(newTo) === tr.selection.from) from = Math.min(from, rest.map(newFrom, -1));
    });
  });
  return from < tr.selection.from ? [{ from, to: tr.selection.from }] : [];
}
const isTypedOver = ({ from, to }: LinkRange, map: Mappable) => map.mapResult(from).deletedAfter && map.mapResult(to).deletedBefore;
const bare = (address: string) => address.replace(/^(https?:\/\/|mailto:)/i, "").replace(/\/$/, "");

/** Every link in the text. One with a bold part is several text nodes, but one link. */
function linksIn(doc: Node): LinkRange[] {
  const found: (LinkRange & { mark: Mark })[] = [];
  doc.descendants((node, pos) => {
    const mark = node.isText && node.marks.find((m) => m.type.name === "link");
    if (!mark) return;
    const last = found.at(-1);
    if (last?.to === pos && last.mark.eq(mark)) {
      last.to += node.nodeSize;
      last.text += node.text;
    } else found.push({ from: pos, to: pos + node.nodeSize, mark, text: node.text!, isAddress: false });
  });
  return found.map(({ from, to, mark, text }) => ({ from, to, text, isAddress: bare(text) === bare(String(mark.attrs.href)) }));
}

/** The text from here to the next space. An image, a mention or a new line counts as one. */
function wordAt(doc: Node, pos: number): string {
  const { parent, parentOffset } = doc.resolve(pos);
  return /^\S*/.exec(parent.textBetween(parentOffset, parent.content.size, undefined, " "))![0];
}

/**
 * The link Tiptap would make of the address that ends here, if it is one. Tried out on a copy, by typing the space it
 * waits for: so the same addresses count. Without what stands around it, like brackets, quotes or a full stop: with
 * those Tiptap often sees no address at all. `start`: where it starts, when that is known. Else a word is taken whole.
 */
function addressBefore(state: EditorState, end: number, start?: number): { from: number; to: number; mark: Mark } | null {
  const $end = state.doc.resolve(end);
  const word = /\S*$/.exec($end.parent.textBetween(0, $end.parentOffset, undefined, " "))![0];
  start ??= end - word.length + /^[^\p{L}\p{N}]*/u.exec(word)![0].length;
  const closing = [...(/[^\p{L}\p{N}/]*$/u.exec(word.slice(Math.max(0, word.length - (end - start))))![0])];
  // As much of it as is an address: a bracket can be part of one.
  for (let stop = end; stop > start; stop -= closing.pop()!.length) {
    let found: { from: number; to: number; mark: Mark } | null = null;
    const tried = state.applyTransaction(state.tr.insertText(" ", stop).insertText(" ", start)).state.doc;
    tried.nodesBetween(start + 1, stop + 1, (node, pos) => {
      const mark = node.isText && node.marks.find((m) => m.type.name === "link");
      if (mark) found = { from: found?.from ?? Math.max(pos - 1, start), to: Math.min(pos - 1 + node.nodeSize, stop), mark };
    });
    if (found || !closing.length) return found;
  }
  return null;
}

/**
 * Keeps a link and its text together while someone types (#286): an address that is typed on in, or changed, opens what
 * it says and not what it said before. What is typed next to a link leaves it alone (#292). Also remembers what was
 * typed, for `finishLinks`.
 */
export const TypedLinks = Extension.create({
  name: "typedLinks",
  addProseMirrorPlugins: () => [
    new Plugin<Typed>({
      key: typed,
      state: {
        init: () => NOTHING,
        apply(tr, was, before) {
          const set = tr.getMeta(typed) as Typed | undefined;
          if (set || !tr.docChanged) return set ?? was;
          if (tr.getMeta("preventUpdate")) return NOTHING; // another text
          if (notTyped(tr)) return untouched(was, tr);
          const { ranges, over } = mapped(was, tr.mapping);
          const now = linksIn(before.doc).filter((link) => link.isAddress && isTypedOver(link, tr.mapping));
          return {
            ranges: [...ranges, ...typedIn(tr)],
            over: [...over, ...now.map((link) => ({ at: tr.mapping.map(link.from, -1), wasBare: !WEB.test(link.text) }))],
          };
        },
      },
      appendTransaction(transactions, before, state) {
        if (!transactions.some((tr) => tr.docChanged) || transactions.some(notTyped)) return null;
        const type = state.schema.marks.link!;
        const tr = state.tr;
        const ranges: Typed["ranges"] = [];
        const { over } = typed.getState(state)!;
        for (const link of linksIn(before.doc)) {
          // `own`: where the link's own text ends, without what was typed right behind it.
          let { from, to, to: own, isAddress } = link;
          for (const { mapping } of transactions) {
            if (isTypedOver({ ...link, from, to }, mapping)) isAddress = false; // words for the link now, like a name for the page
            [from, own, to] = [mapping.map(from), mapping.map(own, -1), mapping.map(to)];
          }
          if (to <= from) continue;
          const word = wordAt(state.doc, from);
          const end = from + word.length;
          const wordBefore = wordAt(before.doc, link.from);
          const isSame = state.doc.textBetween(from, own) === link.text;
          if (isAddress && to > end) tr.removeMark(end, to, type); // what follows an address isn't part of it
          if (word === wordBefore) continue;
          const wasOver = over.find(({ at }) => at === from);
          // Words of its own keep their link, until they become an address themselves.
          if (!isAddress && !wasOver && (!WEB.test(word) || (isSame && WEB.test(wordBefore)))) continue;
          const address = addressBefore(state.apply(state.tr.removeMark(from, Math.max(end, to), type)), end, from);
          if (!isAddress && !WEB.test(word) && !(address && (wasOver!.wasBare || /^mailto:/.test(String(address.mark.attrs.href))))) continue;
          if (address) tr.removeMark(from, Math.max(end, to), type).addMark(address.from, address.to, address.mark);
          else if (isAddress && isSame) tr.removeMark(own, Math.max(end, to), type);
          else {
            tr.removeMark(from, Math.max(end, to), type);
            ranges.push({ from, to: end });
          }
        }
        if (!tr.docChanged) return null;
        return tr.setMeta(typed, { ranges: [...typed.getState(state)!.ranges, ...ranges], over });
      },
    }),
  ],
});

/** Makes typed addresses that aren't a link yet one: call it when the text is done (on blur, before posting). */
export function finishLinks(editor: Editor) {
  const { state } = editor;
  const tr = state.tr;
  for (const { from, to } of typed.getState(state)!.ranges) {
    if (!state.doc.resolve(to).parent.isTextblock || wordAt(state.doc, to)) continue; // in the middle of a word
    const address = addressBefore(state, to);
    // Only when some of the address itself was typed: a full stop behind a link someone removed doesn't bring it back.
    if (!address || address.to <= from || state.doc.rangeHasMark(address.from, address.to, address.mark.type)) continue;
    tr.addMark(address.from, address.to, address.mark);
  }
  if (tr.docChanged) editor.view.dispatch(tr.setMeta(typed, NOTHING).setMeta("preventAutolink", true));
}
