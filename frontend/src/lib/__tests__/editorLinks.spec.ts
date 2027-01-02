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
const A = (href: string, text = href) => `<a target="_blank" rel="noopener noreferrer" href="${href}">${text}</a>`;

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
    const done = `<p>see ${A("https://example.com/a")}</p>`;
    expect(last()).toBe(done); // what is saved while typing already has it
    expect(editor.getHTML()).toBe("<p>see https://example.com/a</p>");
    blur(dom);
    expect(editor.getHTML()).toBe(done);
    expect(last()).toBe(done);
  });

  it("also when a full stop ends the sentence, which isn't part of the address", async () => {
    const { editor, dom, last } = await open("description");
    type(editor, "see https://example.com/a.");
    blur(dom);
    expect(last()).toBe(`<p>see ${A("https://example.com/a")}.</p>`);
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

  it.each(KINDS)("typing on in an address opens all of it, not the half it was when the editor was left (%s)", async (kind) => {
    const { editor, dom, last } = await open(kind);
    type(editor, "https://example.com/");
    blur(dom);
    expect(last()).toBe(`<p>${A("https://example.com/")}</p>`);

    type(editor, "campaign");
    blur(dom);
    expect(last()).toBe(`<p>${A("https://example.com/campaign")}</p>`);
    type(editor, "/2027 ");
    type(editor, "is out");
    blur(dom);
    expect(last()).toBe(`<p>${A("https://example.com/campaign/2027")} is out</p>`);
  });

  it("the same for a change inside it, and a word after a space leaves it alone", async () => {
    const { editor, dom, last } = await open("description");
    type(editor, "https://example.com/abc");
    blur(dom);
    editor.commands.deleteRange({ from: editor.state.doc.content.size - 2, to: editor.state.doc.content.size - 1 });
    blur(dom);
    expect(last()).toBe(`<p>${A("https://example.com/ab")}</p>`);

    type(editor, " and more");
    blur(dom);
    expect(last()).toBe(`<p>${A("https://example.com/ab")} and more</p>`);
  });

  it.each([
    ["a saved address typed on in", "https://example.com/a", ["b"], A("https://example.com/ab")],
    ["the end of a sentence isn't part of it", "https://example.com/a", ["."], `${A("https://example.com/a")}.`],
    ["until more follows", "https://example.com/a", [".", "h", "tml"], A("https://example.com/a.html")],
    ["text after a space", "https://example.com/a", [" ", "x"], `${A("https://example.com/a")} x`],
    ["a closing bracket", "https://example.com/a", [")", "."], `${A("https://example.com/a")}).`],
    ["a quote", "https://example.com/a", ['"', " ", "x"], `${A("https://example.com/a")}" x`],
    ["brackets that belong to it", "https://example.com/a", ["_", "(", "b", ")"], A("https://example.com/a_(b)")],
  ])("%s", async (_, address, typed, expected) => {
    const { editor, dom, last } = await open("description", `<p>${A(address)}</p>`);
    editor.commands.setTextSelection(editor.state.doc.content.size - 1);
    for (const text of typed) type(editor, text);
    blur(dom);
    expect(last()).toBe(`<p>${expected}</p>`);
  });

  it("changes an address between brackets, and finds one that was typed there", async () => {
    const { editor, dom, last } = await open("description", `<p>(see ${A("https://example.com/a")})</p>`);
    editor.commands.setTextSelection(editor.state.doc.content.size - 2);
    type(editor, "b");
    blur(dom);
    expect(last()).toBe(`<p>(see ${A("https://example.com/ab")})</p>`);

    editor.commands.clearContent();
    type(editor, "(https://example.com/c");
    blur(dom);
    expect(last()).toBe(`<p>(${A("https://example.com/c")}</p>`);
    type(editor, ").");
    blur(dom);
    expect(last()).toBe(`<p>(${A("https://example.com/c")}).</p>`);
  });

  it("still finds it after a link was made somewhere else, or something else was undone", async () => {
    const { editor, dom, last } = await open("description", "<p>word</p><p></p>");
    editor.commands.setTextSelection(7);
    type(editor, "https://example.com/a");
    editor.chain().setTextSelection({ from: 1, to: 5 }).setLink({ href: "https://example.com/b" }).run();
    blur(dom);
    expect(last()).toContain(A("https://example.com/b", "word"));
    expect(last()).toContain(A("https://example.com/a"));
  });

  it("a link removed right after typing in it doesn't come back", async () => {
    const { editor, dom, last } = await open("description", `<p>${A("https://example.com/a")}</p>`);
    editor.commands.setTextSelection(editor.state.doc.content.size - 1);
    type(editor, "b");
    editor.chain().extendMarkRange("link").unsetLink().run();
    blur(dom);
    expect(last()).toBe("<p>https://example.com/ab</p>");
  });

  it("an address emptied to its start and typed again opens the new one", async () => {
    const { editor, dom, last } = await open("description", `<p>${A("https://example.com")}</p>`);
    editor.commands.setTextSelection(editor.state.doc.content.size - 1);
    for (let end = editor.state.doc.content.size - 1; end > 9; end--) editor.commands.deleteRange({ from: end - 1, to: end });
    blur(dom);
    expect(last()).toBe("<p>https://</p>");
    for (const c of "other.be") type(editor, c);
    blur(dom);
    expect(last()).toBe(`<p>${A("https://other.be")}</p>`);
  });

  it("words typed over an address keep the link, another address doesn't", async () => {
    const { editor, dom, last } = await open("description", `<p>${A("https://example.com/a")}</p>`);
    editor.commands.setTextSelection({ from: 1, to: editor.state.doc.content.size - 1 });
    for (const c of "Brief") type(editor, c);
    expect(last()).toBe(`<p>${A("https://example.com/a", "Brief")}</p>`);

    editor.commands.setTextSelection({ from: 1, to: editor.state.doc.content.size - 1 });
    for (const c of "https://other.be/b") type(editor, c);
    blur(dom);
    expect(last()).toBe(`<p>${A("https://other.be/b")}</p>`);
  });

  it("a link with words of its own stays as it is when they change", async () => {
    const { editor, last } = await open("description", `<p>${A("https://example.com/a", "the brief")}</p>`);
    editor.commands.setTextSelection(5);
    type(editor, "new ");
    expect(last()).toBe(`<p>${A("https://example.com/a", "the new brief")}</p>`);
  });

  it("a removed link doesn't come back after typing somewhere else", async () => {
    const { editor, dom, last } = await open("description");
    type(editor, "https://example.com/a");
    blur(dom);
    editor.chain().extendMarkRange("link").unsetLink().run();
    editor.commands.setTextSelection(1);
    type(editor, "x ");
    editor.commands.setTextSelection(editor.state.doc.content.size - 1);
    blur(dom);
    expect(last()).toBe("<p>x https://example.com/a</p>");
  });

  it("finds the address also when the cursor went somewhere else, or text is selected", async () => {
    const { editor, dom, last } = await open("description");
    type(editor, "see https://example.com/a");
    editor.commands.setTextSelection({ from: 1, to: 4 });
    blur(dom);
    expect(last()).toBe(`<p>see ${A("https://example.com/a")}</p>`);
  });

  it("finds it after a word was fixed in another paragraph, and more than one", async () => {
    const { editor, dom, last } = await open("description", "<p>teh</p><p></p>");
    editor.commands.setTextSelection(6);
    type(editor, "https://example.com/a");
    editor.commands.setTextSelection({ from: 1, to: 4 });
    type(editor, "www.example.com");
    blur(dom);
    expect(last()).toContain(A("https://example.com/a"));
    expect(last()).toContain("www.example.com</a>");
  });

  describe("typing right next to a link (#292)", () => {
    const LONG = "https://docs.example.com/document/d/1AbCdEf/edit";
    const behind = (editor: Editor) => editor.commands.setTextSelection(editor.state.doc.content.size - 1);
    const each = (editor: Editor, text: string) => [...text].forEach((c) => type(editor, c));

    it.each([
      ["a shortened address", LONG, "https://docs.example.com/document/d/1Ab…"],
      ["a tracking link", "https://track.example.com/x?to=1", "https://example.com"],
    ])("keeps where %s goes", async (_, href, text) => {
      const { editor, dom } = await open("description", `<p>${A(href, text)}</p>`);
      behind(editor);
      each(editor, ".");
      blur(dom);
      const links = dom.querySelectorAll("a");
      expect([links.length, links[0]!.getAttribute("href")]).toEqual([1, href]);
    });

    it("and after taking that full stop away again", async () => {
      const { editor, dom } = await open("description", `<p>${A(LONG, "https://docs.example.com/document/d/1Ab…")}</p>`);
      behind(editor);
      each(editor, ".");
      const end = editor.state.doc.content.size - 1;
      editor.commands.deleteRange({ from: end - 1, to: end });
      blur(dom);
      expect(editor.getHTML()).toBe(`<p>${A(LONG, "https://docs.example.com/document/d/1Ab…")}</p>`);
    });

    it("leaves the next link alone when two follow each other at once", async () => {
      const html = `<p>${A("https://example.com", "example.com")}${A("https://other.test/x", "/Brief")}</p>`;
      const { editor, dom } = await open("description", html);
      behind(editor);
      each(editor, "!");
      blur(dom);
      expect([...dom.querySelectorAll("a")].map((a) => [a.textContent!.replace("!", ""), a.getAttribute("href")])).toEqual([
        ["example.com", "https://example.com"],
        ["/Brief", "https://other.test/x"],
      ]);
    });

    it("what is saved while typing opens what it says, without touching the text someone types in", async () => {
      const { editor, last } = await open("description", `<p>${A("https://example.com/")}</p>`);
      behind(editor);
      each(editor, "campaign");
      expect(last()).toBe(`<p>${A("https://example.com/campaign")}</p>`);
      expect(editor.getHTML()).toBe(`<p>${A("https://example.com/", "https://example.com/campaign")}</p>`);
    });

    it("undo of the last correction doesn't leave a link that opens something else", async () => {
      const { editor, dom } = await open("description", "<p></p>");
      each(editor, "https://example.com/");
      blur(dom);
      each(editor, "campaign");
      blur(dom);
      expect(editor.getHTML()).toBe(`<p>${A("https://example.com/campaign")}</p>`);
      editor.commands.undo();
      blur(dom);
      for (const a of dom.querySelectorAll("a")) expect(a.getAttribute("href")).toBe(a.textContent);
      expect(dom.textContent).toMatch(/^https:\/\/example\.com\//);
    });

    it.each([
      ["another page's address", "https://example.com", "example.com", "example.com/pricing"],
      ["a shortened one", "https://docs.example.com/d/1AbCdEf", "https://docs.example.com/d/1AbCdEf", "https://docs.example.com/d/1Ab…"],
    ])("leaves a link alone that says something else than another link to the same address (%s)", async (_what, href, full, chosen) => {
      const { editor, dom } = await open("description", `<p>${A(href, full)} and ${A(href, chosen)}</p>`);
      behind(editor);
      each(editor, ".");
      blur(dom);
      expect([...dom.querySelectorAll("a")].map((a) => a.getAttribute("href"))).toEqual([href, href]);
    });

    const paste = (editor: Editor, text: string) => editor.view.pasteText(text, new Event("paste") as ClipboardEvent);
    const SHEET = (id: string) => `https://docs.google.com/spreadsheets/d/${id}/edit`;
    it.each([
      ["with a space", " ", A(SHEET("AAA"))],
      ["with a label", " Plan: ", A(SHEET("AAA"))],
      ["behind a name", " ", A(SHEET("AAA"), "Budget")],
    ])("a second address pasted behind a link gets its own link (%s)", async (_what, before, first) => {
      const { editor, dom, last } = await open("description", `<p>${first}</p>`);
      behind(editor);
      paste(editor, before + SHEET("BBB"));
      const done = `<p>${first}${before}${A(SHEET("BBB"))}</p>`;
      expect(last()).toBe(done);
      blur(dom);
      expect(editor.getHTML()).toBe(done);
    });

    it("pasted text: the rest of an address belongs to it, a word in the middle of a name too, and lines stay lines", async () => {
      const { editor, dom } = await open("description", `<p>${A("https://example.com/")}</p><p>${A("https://example.com/b", "Our plan")}</p><p>${A("https://example.com/c", "Brief")}</p>`);
      editor.commands.setTextSelection(editor.state.doc.content.size - 1);
      paste(editor, " one\ntwo");
      editor.commands.setTextSelection(editor.state.doc.child(0).nodeSize + 4);
      paste(editor, " new");
      editor.commands.setTextSelection(editor.state.doc.child(0).nodeSize - 1);
      paste(editor, "campaign");
      blur(dom);
      expect(editor.getHTML()).toBe(
        `<p>${A("https://example.com/campaign")}</p><p>${A("https://example.com/b", "Our new plan")}</p><p>${A("https://example.com/c", "Brief")} one</p><p>two</p>`,
      );
    });

    it("text dropped inside a link stays in it, wherever the cursor is", async () => {
      const { editor } = await open("description", `<p>${A("https://example.com/b", "Our plan")}</p><p>${A("https://example.com/c", "Brief")}</p>`);
      editor.commands.setTextSelection(editor.state.doc.content.size - 1); // right behind the other link
      const drop = (pos: number) => editor.view.someProp("clipboardTextParser", (f) => f("new", editor.state.doc.resolve(pos), false, editor.view));
      expect(drop(4)).toBeFalsy(); // ProseMirror's own way: with the link
      expect(drop(9)?.content.firstChild?.firstChild?.marks).toEqual([]);
    });

    it.each(KINDS)("the link button shows what the link says now (%s)", async (kind) => {
      const { wrapper, editor } = await open(kind, `<p>${A("https://example.com/")}</p>`);
      behind(editor);
      each(editor, "campaign");
      await wrapper.get("button[aria-label='Link']").trigger("click");
      await flushPromises();
      expect(wrapper.findAll("input").map((i) => (i.element as HTMLInputElement).value)).toContain("https://example.com/campaign");
    });

    it("half an address that is clicked opens nothing", async () => {
      const { editor, dom } = await open("description", `<p>${A("https://example.com/a")}</p>`);
      editor.commands.deleteRange({ from: 9, to: 22 });
      const link = dom.querySelector("a")!;
      expect(link.textContent).toBe("https://");
      editor.view.posAtDOM = () => 1;
      expect(click(editor, link)).toBe(false);
      expect(opened).toEqual([]);
    });

    it("opens what it says now, also before the text is left", async () => {
      const { editor, dom } = await open("description", `<p>${A("https://example.com/a")}</p>`);
      behind(editor);
      each(editor, "bc");
      const link = dom.querySelector("a")!;
      editor.view.posAtDOM = () => 1;
      expect(click(editor, link)).toBe(true);
      expect(opened.map((o) => o.href)).toEqual(["https://example.com/abc"]);
    });

    it("remembers places, not letters, and nothing once the text is left", async () => {
      const { editor, dom } = await open("description", "<p></p><p>old</p>");
      editor.commands.setTextSelection(1);
      each(editor, "A long text that ends in a full stop. ".repeat(20).trim());
      const tried = vi.spyOn(Object.getPrototypeOf(editor.state), "applyTransaction");
      blur(dom);
      const first = tried.mock.calls.length;
      blur(dom);
      expect(first).toBeLessThan(10);
      expect(tried.mock.calls.length).toBeLessThanOrEqual(first + 1); // the editor's own for the blur
    });

    it.each([
      ["words glued in front", `URL:${A("https://example.com/page")}`, ".", `URL:${A("https://example.com/page")}.`],
      ["the same, typed on", `URL:${A("https://example.com/page")}`, "/2", `URL:${A("https://example.com/page/2")}`],
      ["a possessive", A("https://example.com", "example.com"), "'s plan", `${A("https://example.com", "example.com")}'s plan`],
      ["letters that make it no address", A("https://example.com", "example.com"), "mm", `${A("https://example.com", "example.com")}mm`],
      ["letters that make it another one", A("https://example.co", "example.co"), "m", A("https://example.com", "example.com")],
    ])("keeps the link: %s", async (_, html, typed, expected) => {
      const { editor, dom } = await open("description", `<p>${html}</p>`);
      behind(editor);
      each(editor, typed);
      blur(dom);
      expect(editor.getHTML()).toBe(`<p>${expected}</p>`);
    });

    it.each([
      ["an email over an email", A("mailto:old@example.com", "old@example.com"), "new@example.com", A("mailto:new@example.com", "new@example.com")],
      ["a site over a site", A("https://example.com", "example.com"), "other.com", A("https://other.com", "other.com")],
      ["an email over a web address", A("https://example.com/a"), "new@example.com", A("mailto:new@example.com", "new@example.com")],
      // A name for the page: .zip and .md are sites too, and a link must not go to a file's name.
      ["a file's name over an email", A("mailto:old@example.com", "old@example.com"), "spring.zip", A("mailto:old@example.com", "spring.zip")],
      ["a file's name over a site", A("https://example.com", "example.com"), "index.html", A("https://example.com", "index.html")],
      ["a file's name over a web address", A("https://example.com/a"), "spring.zip", A("https://example.com/a", "spring.zip")],
      ["a word over a site", A("https://example.com", "example.com"), "Brief", A("https://example.com", "Brief")],
    ])("typed over a link, %s", async (_, html, typed, expected) => {
      const { editor, dom } = await open("description", `<p>Ask ${html} now</p>`);
      const from = 5;
      // As in a browser: what is typed over a link's text is in the link.
      const link = editor.state.doc.nodeAt(from)!;
      const [first, ...rest] = typed;
      editor.view.dispatch(editor.state.tr.replaceWith(from, from + link.nodeSize, editor.schema.text(first!, link.marks)));
      editor.commands.setTextSelection(from + 1);
      each(editor, rest.join(""));
      blur(dom);
      expect(editor.getHTML()).toBe(`<p>Ask ${expected} now</p>`);
    });

    it("also when words were put in front of it halfway", async () => {
      const { editor, dom } = await open("description", `<p>Hi ${A("mailto:old@example.com", "old@example.com")} now</p>`);
      editor.view.dispatch(editor.state.tr.replaceWith(4, 19, editor.schema.text("new@exam", editor.state.doc.nodeAt(4)!.marks)));
      editor.view.dispatch(editor.state.tr.insert(4, editor.schema.text("Ask ")));
      editor.commands.setTextSelection(16);
      each(editor, "ple.com");
      blur(dom);
      expect(editor.getHTML()).toBe(`<p>Hi Ask ${A("mailto:new@example.com", "new@example.com")} now</p>`);
    });

    it("a removed link stays removed when the sentence ends behind it, and another address there is still found", async () => {
      const { editor, dom } = await open("description");
      each(editor, "booking.com");
      blur(dom);
      expect(editor.getHTML()).toContain("<a ");
      editor.chain().extendMarkRange("link").unsetLink().run();
      behind(editor);
      each(editor, ".");
      blur(dom);
      expect(editor.getHTML()).toBe("<p>booking.com.</p>");
      each(editor, " See https://example.com/a");
      blur(dom);
      expect(editor.getHTML()).toContain(`See ${A("https://example.com/a")}</p>`);
      expect(dom.querySelectorAll("a")).toHaveLength(1);
    });
  });
});
