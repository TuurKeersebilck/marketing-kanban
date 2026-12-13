import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import TicketAttachments from "@/components/tickets/TicketAttachments.vue";
import { ATTACHMENT_MAX_BYTES, attachmentService, type Attachment } from "@/services/attachments";

vi.mock("@/services/attachments", async (orig) => ({
  ...(await orig<typeof import("@/services/attachments")>()),
  attachmentService: { list: vi.fn(), upload: vi.fn(), remove: vi.fn(), content: vi.fn() },
}));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const file = (over: Partial<Attachment> = {}): Attachment => ({
  id: "a1", ticketId: "t1", fileName: "brief.pdf", contentType: "application/pdf", size: 2_400_000, isInline: false,
  uploadedBy: { id: "u1", displayName: "Ann" }, createdAt: "2026-12-11T09:00:00Z", url: "/api/boards/b1/attachments/a1", ...over,
});

function mountSection(editable = true) {
  return mount(TicketAttachments, { props: { boardId: "b1", ticketId: "t1", editable }, attachTo: document.body });
}

describe("TicketAttachments", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(attachmentService.list).mockResolvedValue([file()]);
  });
  afterEach(() => {
    document.body.innerHTML = "";
  });

  it("lists the files with size and uploader, and a download link", async () => {
    const wrapper = mountSection();
    await flushPromises();

    const row = wrapper.get("[data-testid='attachment-brief.pdf']");
    expect(row.text()).toContain("2.3 MB");
    expect(row.text()).toContain("Ann");
    expect(row.get("a").attributes("href")).toBe("/api/boards/b1/attachments/a1");
    wrapper.unmount();
  });

  it("opens a file it can show in the preview, and leaves the rest a download (#135)", async () => {
    vi.mocked(attachmentService.list).mockResolvedValue([file(), file({ id: "a2", fileName: "deck.pptx", contentType: "application/vnd.ms-powerpoint" })]);
    vi.mocked(attachmentService.content).mockReturnValue(new Promise(() => {})); // still loading is enough here
    const wrapper = mountSection();
    await flushPromises();

    const deck = wrapper.get("[data-testid='attachment-deck.pptx']");
    expect(deck.find("[data-testid=attachment-preview-open]").exists()).toBe(false);
    expect(deck.get("a").attributes("download")).toBe("deck.pptx");

    await wrapper.get("[data-testid='attachment-brief.pdf'] [data-testid=attachment-preview-open]").trigger("click");
    await flushPromises();
    expect(document.querySelector("[data-testid=attachment-preview-title]")?.textContent).toBe("brief.pdf");
    expect(attachmentService.content).toHaveBeenCalledWith("b1", "a1", "arraybuffer", expect.any(AbortSignal));
    wrapper.unmount();
  });

  it("uploads picked files, but never one over 25 MB", async () => {
    vi.mocked(attachmentService.upload).mockResolvedValue(file({ id: "a2", fileName: "plan.txt", size: 12 }));
    const wrapper = mountSection();
    await flushPromises();
    const big = new File(["x"], "huge.mov");
    Object.defineProperty(big, "size", { value: ATTACHMENT_MAX_BYTES + 1 });

    await (wrapper.vm as unknown as { upload: (f: File[]) => Promise<void> }).upload([big, new File(["plan"], "plan.txt")]);
    await flushPromises();

    expect(error).toHaveBeenCalledWith("huge.mov is larger than 25 MB.");
    expect(attachmentService.upload).toHaveBeenCalledTimes(1);
    expect(wrapper.find("[data-testid='attachment-plan.txt']").exists()).toBe(true);
    expect(wrapper.emitted("changed")).toHaveLength(1);
    wrapper.unmount();
  });

  it("deletes only after the confirm", async () => {
    vi.mocked(attachmentService.remove).mockResolvedValue();
    const wrapper = mountSection();
    await flushPromises();

    await wrapper.get("[data-testid=attachment-delete]").trigger("click");
    await flushPromises();
    expect(attachmentService.remove).not.toHaveBeenCalled();
    document.querySelector<HTMLButtonElement>("[data-testid=attachment-delete-confirm]")!.click();
    await flushPromises();

    expect(attachmentService.remove).toHaveBeenCalledWith("b1", "a1");
    expect(wrapper.find("[data-testid='attachment-brief.pdf']").exists()).toBe(false);
    wrapper.unmount();
  });

  it("is read-only without edit rights", async () => {
    const wrapper = mountSection(false);
    await flushPromises();

    expect(wrapper.find("[data-testid=attachment-add]").exists()).toBe(false);
    expect(wrapper.find("[data-testid=attachment-delete]").exists()).toBe(false);
    wrapper.unmount();
  });
});
