import { describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import type { Editor } from "@tiptap/core";
import DescriptionEditor from "@/components/tickets/DescriptionEditor.vue";

const templates = [
  { id: "t1", name: "Newsletter", body: "<h2>Goal</h2><p></p><h2>Audience</h2>" },
  { id: "t2", name: "Campaign", body: "<p>Budget and dates</p>" },
];

describe("description templates (#192)", () => {
  async function mountIt(props: Record<string, unknown> = {}) {
    const wrapper = mount(DescriptionEditor, { props: { content: null, revision: 1, editable: true, templates, ...props }, attachTo: document.body });
    await flushPromises();
    return wrapper;
  }
  const row = (w: Awaited<ReturnType<typeof mountIt>>) => w.find("[data-testid=description-templates]");
  const editorOf = (w: Awaited<ReturnType<typeof mountIt>>) => (w.vm as unknown as { editor: Editor }).editor;

  it("fills an empty description on a click; undo brings the empty one back", async () => {
    const w = await mountIt();
    expect(row(w).findAll("button").map((b) => b.text())).toEqual(["Newsletter", "Campaign"]);
    await row(w).findAll("button")[0]!.trigger("click");
    await flushPromises();

    expect(w.emitted("update:content")!.at(-1)![0]).toMatch(/^<h2>Goal<\/h2><p><\/p><h2>Audience<\/h2>/);
    expect(editorOf(w).state.selection.from).toBe(1); // typing goes on at the start
    await vi.waitFor(() => expect(row(w).exists()).toBe(false)); // the editor's state follows a frame later

    editorOf(w).commands.undo();
    await flushPromises();
    expect(w.emitted("update:content")!.at(-1)).toEqual([null]);
    await vi.waitFor(() => expect(row(w).exists()).toBe(true));
    w.unmount();
  });

  it("isn't there once there is text, or when the text can't be changed", async () => {
    const w = await mountIt();
    editorOf(w).commands.insertContent("Hello");
    await vi.waitFor(() => expect(row(w).exists()).toBe(false));
    w.unmount();

    for (const props of [{ content: "<p>Text</p>" }, { editable: false }, { templates: [] }, { templates: undefined }]) {
      const other = await mountIt(props);
      expect(row(other).exists()).toBe(false);
      other.unmount();
    }
  });

  it("isn't there while an image is on its way into the text", async () => {
    let arrive!: (src: string | null) => void;
    const w = await mountIt({ uploadImage: () => new Promise((resolve) => (arrive = resolve)) });
    const paste = new Event("paste", { bubbles: true, cancelable: true });
    Object.assign(paste, { clipboardData: { files: [new File(["x"], "a.png", { type: "image/png" })], getData: () => "", types: ["Files"] } });
    w.get(".ProseMirror").element.dispatchEvent(paste);
    await flushPromises();
    expect(row(w).exists()).toBe(false);
    arrive(null); // it failed
    await flushPromises();
    expect(row(w).exists()).toBe(true);
    w.unmount();
  });
});

describe("DescriptionEditor", () => {
  it("adds a link without sending the form it is in", async () => {
    const submitted = vi.fn((e: Event) => e.preventDefault());
    const form = document.body.appendChild(document.createElement("form"));
    form.addEventListener("submit", submitted);
    const w = mount(DescriptionEditor, { props: { content: "<p>Word</p>", revision: 1, editable: true, framed: true }, attachTo: form });
    await flushPromises();
    (w.vm as unknown as { editor: Editor }).editor.commands.selectAll();
    for (const how of ["Enter", "click"]) {
      await w.get("[aria-label=Link]").trigger("click");
      const input = w.get("[data-testid=description-link-form] input");
      await input.setValue(`${how.toLowerCase()}.example.test`);
      if (how === "Enter") {
        const key = new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true });
        input.element.dispatchEvent(key);
        expect(key.defaultPrevented).toBe(true); // what keeps the browser from sending the form
      } else await w.get("[data-testid=description-link-form] button").trigger("click");
      await flushPromises();
      expect(w.emitted("update:content")!.at(-1)![0]).toContain(`https://${how.toLowerCase()}.example.test`);
      expect(w.find("[data-testid=description-link-form]").exists()).toBe(false);
    }
    expect(submitted).not.toHaveBeenCalled();
    w.unmount();
    form.remove();
  });

  it("tells screen readers when it can't be changed", async () => {
    const w = mount(DescriptionEditor, { props: { content: "<p>Text</p>", revision: 1, editable: false }, attachTo: document.body });
    await flushPromises();
    expect(w.get("[role=textbox]").attributes("aria-readonly")).toBe("true");
    await w.setProps({ editable: true });
    expect(w.get("[role=textbox]").attributes("aria-readonly")).toBe("false");
    w.unmount();
  });
});
