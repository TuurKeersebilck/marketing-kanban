import { afterEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import type { Editor } from "@tiptap/vue-3";
import CommentEditor from "@/components/tickets/CommentEditor.vue";

const people = [
  { id: "11111111-1111-1111-1111-111111111111", displayName: "Bea Peeters" },
  { id: "22222222-2222-2222-2222-222222222222", displayName: "Bert Jansen" },
  { id: "33333333-3333-3333-3333-333333333333", displayName: "Ann Smet" },
];

async function mountEditor(props: Record<string, unknown> = {}) {
  const wrapper = mount(CommentEditor, { props: { people, ...props }, attachTo: document.body });
  await flushPromises();
  const dom = wrapper.get(".ProseMirror").element as HTMLElement & { editor?: Editor };
  return { wrapper, editor: dom.editor!, dom };
}
const key = (dom: HTMLElement, k: string) => dom.dispatchEvent(new KeyboardEvent("keydown", { key: k, bubbles: true, cancelable: true }));
const lastHtml = (wrapper: { emitted: (e: string) => unknown[][] | undefined }) => wrapper.emitted("update:content")?.at(-1)?.[0] as string;

describe("CommentEditor mentions (#94)", () => {
  afterEach(() => (document.body.innerHTML = ""));

  it("@ lists the board's people matching what is typed, and Enter puts in a mention", async () => {
    const { wrapper, editor, dom } = await mountEditor();
    editor.commands.focus();
    editor.commands.insertContent("Hi @be");
    await flushPromises();

    expect(wrapper.findAll("[role=option]").map((o) => o.text())).toEqual(["Bea Peeters", "Bert Jansen"]);
    key(dom, "ArrowDown");
    await flushPromises();
    key(dom, "Enter");
    await flushPromises();

    expect(wrapper.find("[data-testid=mention-list]").exists()).toBe(false);
    expect(lastHtml(wrapper)).toContain('data-type="mention" data-id="22222222-2222-2222-2222-222222222222"');
    expect(lastHtml(wrapper)).toContain("@Bert Jansen");
    wrapper.unmount();
  });

  it("Esc closes the list first, and doesn't leave the editor", async () => {
    const { wrapper, editor, dom } = await mountEditor();
    editor.commands.focus();
    editor.commands.insertContent("@a");
    await flushPromises();
    expect(wrapper.find("[data-testid=mention-list]").exists()).toBe(true);

    key(dom, "Escape");
    await flushPromises();

    expect(wrapper.find("[data-testid=mention-list]").exists()).toBe(false);
    expect(wrapper.emitted("cancel")).toBeUndefined();
    expect(editor.isFocused).toBe(true);
    wrapper.unmount();
  });

  it("shows a mention the server sent (no data-label) with its name, and keeps it when editing", async () => {
    const { wrapper, editor } = await mountEditor({
      content: '<p>Hi <span data-type="mention" data-id="11111111-1111-1111-1111-111111111111">@Bea Peeters</span></p>',
    });
    expect(wrapper.get("span[data-type=mention]").text()).toBe("@Bea Peeters");

    editor.commands.focus("end");
    editor.commands.insertContent(" thanks");
    await flushPromises();
    expect(lastHtml(wrapper)).toContain('data-id="11111111-1111-1111-1111-111111111111" data-label="Bea Peeters"');
    wrapper.unmount();
  });

  it("finds people by full name, and hides when what follows the @ is just a sentence", async () => {
    const { wrapper, editor, dom } = await mountEditor();
    editor.commands.focus();
    editor.commands.insertContent("@Bea P");
    await flushPromises();
    expect(wrapper.findAll("[role=option]").map((o) => o.text())).toEqual(["Bea Peeters"]);

    editor.commands.insertContent("lease check");
    await flushPromises();
    expect(wrapper.find("[data-testid=mention-list]").exists()).toBe(false);
    key(dom, "Enter"); // a normal Enter again, no mention
    await flushPromises();
    expect(lastHtml(wrapper)).not.toContain("data-type=\"mention\"");
    wrapper.unmount();
  });

  it("Esc on an open list doesn't reach the panel around it", async () => {
    const { wrapper, editor, dom } = await mountEditor();
    const outside = vi.fn();
    document.body.addEventListener("keydown", outside);
    editor.commands.focus();
    editor.commands.insertContent("@a");
    await flushPromises();
    key(dom, "Escape");
    await flushPromises();
    expect(outside).not.toHaveBeenCalled();
    document.body.removeEventListener("keydown", outside);
    wrapper.unmount();
  });

  it("offers nothing without people", async () => {
    const { wrapper, editor } = await mountEditor({ people: [] });
    editor.commands.focus();
    editor.commands.insertContent("@be");
    await flushPromises();
    expect(wrapper.find("[data-testid=mention-list]").exists()).toBe(false);
    wrapper.unmount();
  });
});
