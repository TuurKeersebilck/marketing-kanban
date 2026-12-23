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
});
