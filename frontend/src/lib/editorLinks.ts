import type { Editor } from "@tiptap/core";
import type { Mark, Node } from "@tiptap/pm/model";
import { type EditorState, Plugin, PluginKey, type Transaction } from "@tiptap/pm/state";
import type { Step } from "@tiptap/pm/transform";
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
  /** The text is the address itself, not words someone chose for it. */
  isAddress: boolean;
}

/** Where typed text ends: an address that ends there isn't a link yet. */
const typedEnds = new PluginKey<number[]>("typedEnds");
/** Not typing: a link made or removed with the button, text put in by the app, undo. What someone took away must not come back. */
const notTyped = (tr: Transaction) => ["preventAutolink", "preventUpdate", "history$"].some((m) => tr.getMeta(m));
/** The places a link button or undo did nothing to: an address typed there still has to become a link. */
const untouched = (ends: number[], tr: Transaction) =>
  ends.flatMap((end) => {
    for (const step of tr.steps as (Step & { from?: number; to?: number })[]) {
      if (step.from !== undefined && step.to !== undefined && step.from <= end && end <= step.to) return [];
      end = step.getMap().map(end);
    }
    return [end];
  });
const bare = (address: string) => address.replace(/^(https?:\/\/|mailto:)/i, "").replace(/\/$/, "");

/** Every link in the text. One with a bold part is several text nodes, but one link. */
function linksIn(doc: Node): LinkRange[] {
  const found: (LinkRange & { mark: Mark; text: string })[] = [];
  doc.descendants((node, pos) => {
    const mark = node.isText && node.marks.find((m) => m.type.name === "link");
    if (!mark) return;
    const last = found.at(-1);
    if (last?.to === pos && last.mark.eq(mark)) {
      last.to += node.nodeSize;
      last.text += node.text;
    } else found.push({ from: pos, to: pos + node.nodeSize, mark, text: node.text!, isAddress: false });
  });
  return found.map(({ from, to, mark, text }) => ({ from, to, isAddress: bare(text) === bare(String(mark.attrs.href)) }));
}

/** The text from here to the next space. An image, a mention or a new line counts as one. */
function wordAt(doc: Node, pos: number): string {
  const { parent, parentOffset } = doc.resolve(pos);
  return /^\S*/.exec(parent.textBetween(parentOffset, parent.content.size, undefined, " "))![0];
}

/**
 * The link Tiptap would make of the address that ends here, if it is one. Tried out on a copy, by typing the space it
 * waits for: so the same addresses count. Without what stands around it, like brackets, quotes or a full stop: with
 * those Tiptap often sees no address at all.
 */
function addressBefore(state: EditorState, end: number): { from: number; to: number; mark: Mark } | null {
  const $end = state.doc.resolve(end);
  const word = /\S*$/.exec($end.parent.textBetween(0, $end.parentOffset, undefined, " "))![0];
  const start = end - word.length + /^[^\p{L}\p{N}]*/u.exec(word)![0].length;
  const closing = [...(/[^\p{L}\p{N}/]*$/u.exec(word)![0])];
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
 * it says and not what it said before. Also remembers where was typed, for `finishLinks`.
 */
export const TypedLinks = Extension.create({
  name: "typedLinks",
  addProseMirrorPlugins: () => [
    new Plugin<number[]>({
      key: typedEnds,
      state: {
        init: () => [],
        apply(tr, ends) {
          const set = tr.getMeta(typedEnds) as number[] | undefined;
          if (set || !tr.docChanged) return set ?? ends;
          if (tr.getMeta("preventUpdate")) return []; // another text
          if (notTyped(tr)) return untouched(ends, tr);
          // An end moves along with what is typed right behind it.
          return [...new Set([...ends.map((end) => tr.mapping.map(end)), ...(tr.selection.empty ? [tr.selection.from] : [])])];
        },
      },
      appendTransaction(transactions, before, state) {
        if (!transactions.some((tr) => tr.docChanged) || transactions.some(notTyped)) return null;
        const type = state.schema.marks.link!;
        const tr = state.tr;
        const ends: number[] = [];
        for (const link of linksIn(before.doc)) {
          let { from, to, isAddress } = link;
          for (const { mapping } of transactions) {
            // Typed over as a whole: words for the link now, like a name for the page.
            if (mapping.mapResult(from).deletedAfter && mapping.mapResult(to).deletedBefore) isAddress = false;
            [from, to] = [mapping.map(from), mapping.map(to)];
          }
          if (to <= from) continue;
          const word = wordAt(state.doc, from);
          const end = from + word.length;
          if (link.isAddress && isAddress && to > end) tr.removeMark(end, to, type); // what follows an address isn't part of it
          if (word === wordAt(before.doc, link.from) || (!isAddress && !/^(https?:\/\/|www\.)/i.test(word))) continue;
          tr.removeMark(from, Math.max(end, to), type);
          const address = addressBefore(state.apply(state.tr.removeMark(from, Math.max(end, to), type)), end);
          if (address) tr.addMark(address.from, address.to, address.mark);
          else ends.push(end);
        }
        if (!tr.docChanged) return null;
        return tr.setMeta(typedEnds, [...new Set([...typedEnds.getState(state)!, ...ends])]);
      },
    }),
  ],
});

/** Makes typed addresses that aren't a link yet one: call it when the text is done (on blur, before posting). */
export function finishLinks(editor: Editor) {
  const { state } = editor;
  const tr = state.tr;
  for (const end of typedEnds.getState(state)!) {
    if (!state.doc.resolve(end).parent.isTextblock || wordAt(state.doc, end)) continue; // in the middle of a word
    const address = addressBefore(state, end);
    if (address && !state.doc.rangeHasMark(address.from, address.to, address.mark.type)) tr.addMark(address.from, address.to, address.mark);
  }
  if (tr.docChanged) editor.view.dispatch(tr.setMeta(typedEnds, []).setMeta("preventAutolink", true));
}
