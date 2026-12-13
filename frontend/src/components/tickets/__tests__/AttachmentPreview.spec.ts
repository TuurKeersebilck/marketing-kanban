import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defineComponent, h, onMounted, ref } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import AttachmentPreview from "@/components/tickets/AttachmentPreview.vue";
import { TEXT_PREVIEW_MAX_BYTES } from "@/lib/attachmentPreview";
import { attachmentService, type Attachment } from "@/services/attachments";

vi.mock("@/services/attachments", async (orig) => ({
  ...(await orig<typeof import("@/services/attachments")>()),
  attachmentService: { content: vi.fn() },
}));
// pdf.js needs a real canvas and worker: the pages component is checked in the browser, here it only reports back.
const pdfSeen = vi.fn();
vi.mock("@/components/tickets/PdfPages.vue", () => ({
  default: defineComponent({
    props: { data: { type: ArrayBuffer, required: true } },
    emits: ["loaded", "failed"],
    setup(props, { emit }) {
      onMounted(() => {
        pdfSeen(props.data);
        emit("loaded", 3);
      });
      return () => h("div", { "data-testid": "pdf-pages" });
    },
  }),
}));

const file = (id: string, fileName: string, contentType: string): Attachment => ({
  id, ticketId: "t1", fileName, contentType, size: 1200, isInline: false,
  uploadedBy: { id: "u1", displayName: "Ann" }, createdAt: "2026-12-13T09:00:00Z", url: `/api/boards/b1/attachments/${id}`,
});
const notes = file("a1", "notes.txt", "text/plain");
const brief = file("a2", "brief.pdf", "application/pdf");
const clip = file("a3", "clip.mov", "video/quicktime");

const q = <T extends Element = HTMLElement>(id: string) => document.querySelector<T>(`[data-testid=${id}]`);

function mountPreview(files: Attachment[], start: Attachment) {
  const current = ref<Attachment | null>(start);
  const wrapper = mount(
    defineComponent({
      setup: () => () =>
        h(AttachmentPreview, { boardId: "b1", files, file: current.value, "onUpdate:file": (v: Attachment | null) => (current.value = v) }),
    }),
    { attachTo: document.body },
  );
  return { wrapper, current };
}

describe("AttachmentPreview (#135)", () => {
  beforeEach(() => vi.resetAllMocks());
  afterEach(() => {
    document.body.innerHTML = "";
  });

  it("shows text as text: markup in a file never becomes part of the page", async () => {
    vi.mocked(attachmentService.content).mockResolvedValue(new Blob(['<img src=x onerror="alert(1)"><script>alert(2)</script>\nhello']));
    const { wrapper } = mountPreview([notes], notes);
    await flushPromises();

    const pre = q("attachment-preview-text")!;
    expect(pre.textContent).toContain("<script>alert(2)</script>");
    expect(pre.querySelector("img, script")).toBeNull();
    expect(attachmentService.content).toHaveBeenCalledWith("b1", "a1", "blob", expect.any(AbortSignal));
    expect(q("attachment-preview-title")!.textContent).toBe("notes.txt");
    wrapper.unmount();
  });

  it("shows only the start of a long text and says so", async () => {
    vi.mocked(attachmentService.content).mockResolvedValue(new Blob(["x".repeat(TEXT_PREVIEW_MAX_BYTES + 10)]));
    const { wrapper } = mountPreview([notes], notes);
    await flushPromises();

    const shown = q("attachment-preview-text")!.textContent!;
    expect(shown).toContain("Only the start is shown here");
    expect(shown.split("x").length - 1).toBe(TEXT_PREVIEW_MAX_BYTES);
    wrapper.unmount();
  });

  it("offers the download when the file can't be shown", async () => {
    vi.mocked(attachmentService.content).mockRejectedValue(new Error("404"));
    const { wrapper } = mountPreview([notes], notes);
    await flushPromises();

    const failed = q("attachment-preview-failed")!;
    expect(failed.textContent).toContain("can't be shown here");
    expect(failed.querySelector("a")!.getAttribute("href")).toBe("/api/boards/b1/attachments/a1");
    expect(failed.querySelector("a")!.hasAttribute("download")).toBe(true);
    wrapper.unmount();
  });

  it("hands a PDF's bytes to the pages", async () => {
    const bytes = new ArrayBuffer(8);
    vi.mocked(attachmentService.content).mockResolvedValue(bytes);
    const { wrapper } = mountPreview([brief], brief);
    await flushPromises();
    await flushPromises();

    expect(attachmentService.content).toHaveBeenCalledWith("b1", "a2", "arraybuffer", expect.any(AbortSignal));
    expect(pdfSeen).toHaveBeenCalledWith(bytes);
    expect(q("attachment-preview-loading")).toBeNull();
    wrapper.unmount();
  });

  it("plays video from a blob typed by its own list", async () => {
    const created: Blob[] = [];
    const create = vi.spyOn(URL, "createObjectURL").mockImplementation((b) => {
      created.push(b as Blob);
      return "blob:preview";
    });
    const revoke = vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
    vi.mocked(attachmentService.content).mockResolvedValue(new Blob(["<html>"], { type: "text/html" }));
    const { wrapper } = mountPreview([clip], clip);
    await flushPromises();

    expect(created[0]!.type).toBe("video/mp4");
    expect(q<HTMLVideoElement>("attachment-preview-video")!.getAttribute("src")).toBe("blob:preview");
    wrapper.unmount();
    expect(revoke).toHaveBeenCalledWith("blob:preview");
    create.mockRestore();
    revoke.mockRestore();
  });

  it("offers the download when a file is no longer one it can show", async () => {
    const { wrapper } = mountPreview([], file("a9", "deck.pptx", "application/vnd.ms-powerpoint"));
    await flushPromises();

    expect(q("attachment-preview-failed")).not.toBeNull();
    expect(q("attachment-preview-loading")).toBeNull();
    wrapper.unmount();
  });

  it("steps through the files with the buttons and the arrow keys", async () => {
    vi.mocked(attachmentService.content).mockImplementation(async (_b, id) => (id === "a2" ? new ArrayBuffer(8) : new Blob(["text"])));
    const { wrapper, current } = mountPreview([notes, brief], notes);
    await flushPromises();
    expect(q<HTMLButtonElement>("attachment-preview-prev")!.disabled).toBe(true);

    q("attachment-preview-next")!.click();
    await flushPromises();
    expect(current.value?.id).toBe("a2");
    expect(q("attachment-preview-title")!.textContent).toBe("brief.pdf");
    expect(q<HTMLButtonElement>("attachment-preview-next")!.disabled).toBe(true);

    q("attachment-preview")!.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowLeft", bubbles: true }));
    await flushPromises();
    expect(current.value?.id).toBe("a1");
    wrapper.unmount();
  });
});
