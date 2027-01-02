import type { Editor } from "@tiptap/core";

type View = Editor["view"];
type Transaction = Editor["state"]["tr"];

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

/**
 * Tiptap makes a typed address a link at the space or Enter after it. `finish` does that for an address that is the
 * last thing typed: call it when the text is done (on blur, before posting). One per editor.
 */
export function createLinkFinisher() {
  let typed = false;
  return {
    /** Only after typing: a link that was just removed or undone must not come back. */
    onTransaction({ transaction }: { transaction: Transaction }) {
      if (transaction.docChanged) typed = !["preventAutolink", "preventUpdate", "history$"].some((m) => transaction.getMeta(m));
    },
    finish(editor: Editor) {
      const { state } = editor;
      const { empty, $from } = state.selection;
      const block = $from.parent;
      if (!typed || !empty || /^\S/.test(block.textBetween($from.parentOffset, block.content.size, undefined, " "))) return;
      // What would a space here do? Tried out on a copy of the state, so the same addresses count and no space stays behind.
      const tried = state.applyTransaction(state.tr.insertText(" ")).state.doc;
      const type = state.schema.marks.link!;
      const tr = state.tr;
      tried.nodesBetween($from.start(), $from.pos, (node, pos) => {
        const link = type.isInSet(node.marks);
        if (link && !state.doc.rangeHasMark(pos, pos + node.nodeSize, type)) tr.addMark(pos, pos + node.nodeSize, link);
      });
      if (tr.docChanged) editor.view.dispatch(tr.setMeta("preventAutolink", true));
    },
  };
}
