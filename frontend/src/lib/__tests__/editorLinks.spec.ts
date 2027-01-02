import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import type { Editor } from "@tiptap/core";
import CommentEditor from "@/components/tickets/CommentEditor.vue";
import DescriptionEditor from "@/components/tickets/DescriptionEditor.vue";

const editors = {
  description: (content = "", editable = true) => mount(DescriptionEditor, { props: { content, revision: 1, editable }, attachTo: document.body }),
  comment: (content = "") => mount(CommentEditor, { props: { content }, attachTo: document.body }),
};
type Kind = keyof typeof editors;
async function open(kind: Kind, content?: string, editable?: boolean) {
  const wrapper = editors[kind](content, editable);
  await flushPromises();
  const dom = wrapper.get(".ProseMirror").element as HTMLElement & { editor: Editor };
  return { wrapper, dom, editor: dom.editor, last: () => wrapper.emitted("update:content")?.at(-1)?.[0] as string | undefined };
}
const type = (editor: Editor, text: string) => editor.view.dispatch(editor.state.tr.insertText(text));
const blur = (dom: HTMLElement) => dom.dispatchEvent(new FocusEvent("blur"));
const KINDS: Kind[] = ["description", "comment"];

describe("links in the text editors (#286)", () => {
  let opened: { href: string; target: string; rel: string }[];
  beforeEach(() => {
    opened = [];
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
      opened.push({ href: this.href, target: this.target, rel: this.rel });
    });
  });
  afterEach(() => {
    vi.restoreAllMocks();
    document.body.innerHTML = "";
  });

  /** What ProseMirror does on a click: jsdom has no layout, so it can't find the place itself. */
  function click(editor: Editor, target: Element, init: MouseEventInit = {}) {
    const event = new MouseEvent("click", { bubbles: true, ...init });
    Object.defineProperty(event, "target", { value: target });
    return !!editor.view.someProp("handleClick", (f) => f(editor.view, 1, event));
  }

  it.each(KINDS)("a click opens a link once, in a new tab that can't reach ours (%s)", async (kind) => {
    const { editor, dom } = await open(kind, '<p>See <a href="https://example.com/a"><strong>this</strong></a> or <a href="mailto:ann@example.test">Ann</a></p>');

    expect(click(editor, dom.querySelector("a strong")!)).toBe(true);
    expect(click(editor, dom.querySelectorAll("a")[1]!)).toBe(true);
    expect(opened).toEqual([
      { href: "https://example.com/a", target: "_blank", rel: "noopener noreferrer" },
      { href: "mailto:ann@example.test", target: "_blank", rel: "noopener noreferrer" },
    ]);

    expect(click(editor, dom.querySelector("p")!)).toBe(false);
    expect(click(editor, dom.querySelector("a")!, { button: 2 })).toBe(false);
    expect(opened).toHaveLength(2);
  });

  it("opens nothing but web and email addresses", async () => {
    const { editor } = await open("description", "<p>x</p>");
    const bad = document.createElement("a");
    bad.setAttribute("href", "javascript:alert(1)");
    expect(click(editor, bad)).toBe(false);
    expect(opened).toEqual([]);
  });

  it("leaves a read-only description to the browser, which opens the link itself", async () => {
    const { editor, dom } = await open("description", '<p><a href="https://example.com/a">this</a></p>', false);
    expect(click(editor, dom.querySelector("a")!)).toBe(false);
    expect(opened).toEqual([]);
    expect(dom.querySelector("a")!.target).toBe("_blank");
    expect(dom.querySelector("a")!.rel).toContain("noopener");
  });

  it.each(KINDS)("an address typed last is a link once the editor is left, without a space behind it (%s)", async (kind) => {
    const { editor, dom, last } = await open(kind);
    type(editor, "see https://example.com/a");
    expect(last()).toBe("<p>see https://example.com/a</p>");
    blur(dom);
    expect(last()).toBe('<p>see <a target="_blank" rel="noopener noreferrer" href="https://example.com/a">https://example.com/a</a></p>');
  });

  it("Ctrl + Enter posts the comment with the link in it", async () => {
    const { wrapper, editor, dom, last } = await open("comment");
    type(editor, "https://example.com/a");
    dom.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", ctrlKey: true, bubbles: true, cancelable: true }));
    expect(last()).toContain('href="https://example.com/a"');
    expect(wrapper.emitted("submit")).toHaveLength(1);
  });

  it("a link that was removed or undone doesn't come back", async () => {
    const { editor, dom, last } = await open("description");
    type(editor, "https://example.com/a");
    blur(dom);
    expect(last()).toContain("<a ");

    editor.commands.undo();
    blur(dom);
    expect(editor.getHTML()).toBe("<p>https://example.com/a</p>"); // undo takes the link, not the text

    editor.commands.clearContent();
    type(editor, "https://example.com/a");
    blur(dom);
    expect(editor.getHTML()).toContain("<a ");
    editor.chain().extendMarkRange("link").unsetLink().setTextSelection(editor.state.doc.content.size - 1).run();
    blur(dom);
    expect(last()).toBe("<p>https://example.com/a</p>");
  });

  it("changes nothing when nobody typed, or in the middle of a word", async () => {
    const looked = await open("description", "<p>https://example.com/a</p>");
    looked.editor.commands.setTextSelection(looked.editor.state.doc.content.size - 1);
    blur(looked.dom);
    expect(looked.last()).toBeUndefined();

    const { editor, dom } = await open("description", "<p>.com/a</p>");
    editor.commands.setTextSelection(1);
    type(editor, "https://example.co");
    blur(dom);
    expect(editor.getHTML()).toBe("<p>https://example.co.com/a</p>");
  });
});
