import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { AxiosError, AxiosHeaders } from "axios";
import { createPinia, setActivePinia } from "pinia";
import type { Editor } from "@tiptap/core";
import LegalTextsSection from "@/components/settings/LegalTextsSection.vue";
import DescriptionEditor from "@/components/tickets/DescriptionEditor.vue";
import { legalService, type LegalText } from "@/services/legal";
import { useWorkspaceStore } from "@/stores/workspace";

vi.mock("@/services/legal", async (orig) => ({
  ...(await orig<typeof import("@/services/legal")>()),
  legalService: { get: vi.fn(), all: vi.fn(), save: vi.fn() },
}));
const success = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error: vi.fn() }) }));

/** As axios rejects when the server answers with an error. */
function refused(status: number, code: string, message: string) {
  const config = { headers: new AxiosHeaders() };
  return new AxiosError("Request failed", "ERR_BAD_REQUEST", config, {}, { status, statusText: "", headers: {}, config, data: { code, message } });
}

const privacy: LegalText = { kind: "Privacy", body: "<p>We keep your name.</p>", changedAt: "2026-12-20T10:00:00Z" };

let wrapper: VueWrapper;
async function mountSection(texts: LegalText[]) {
  vi.mocked(legalService.all).mockResolvedValue(texts);
  setActivePinia(createPinia());
  wrapper = mount(LegalTextsSection, { attachTo: document.body });
  await flushPromises();
}
const inDialog = (id: string) => document.querySelector<HTMLElement>(`[data-testid=legal-dialog] [data-testid=${id}]`);
async function openDialog(kind: "privacy" | "terms") {
  await wrapper.get(`[data-testid=legal-edit-${kind}]`).trigger("click");
  await vi.waitFor(() => expect(inDialog("description-editor")).not.toBeNull());
  await flushPromises();
}
const editor = () => (wrapper.findComponent(DescriptionEditor).vm as unknown as { editor: Editor }).editor;
async function submit() {
  inDialog("legal-submit")!.click();
  await flushPromises();
}
function paste(html: string) {
  const event = new Event("paste", { bubbles: true, cancelable: true });
  Object.assign(event, { clipboardData: { files: [], types: ["text/html"], getData: (type: string) => (type === "text/html" ? html : "") } });
  document.querySelector("[data-testid=legal-dialog] .ProseMirror")!.dispatchEvent(event);
}

describe("LegalTextsSection (#239)", () => {
  beforeEach(() => vi.clearAllMocks());
  afterEach(() => wrapper.unmount());

  it("says which texts there are, and links only to those", async () => {
    await mountSection([privacy]);
    expect(wrapper.get("[data-testid=legal-row-privacy]").text()).toContain("Public, last changed on");
    expect(wrapper.get("[data-testid=legal-row-privacy] a").attributes("href")).toBe("/privacy");
    expect(wrapper.get("[data-testid=legal-row-terms]").text()).toContain("None yet");
    expect(wrapper.find("[data-testid=legal-row-terms] a").exists()).toBe(false);
  });

  it("publishes a new text only on the button, and the links elsewhere follow", async () => {
    await mountSection([]);
    vi.mocked(legalService.save).mockResolvedValue([privacy]);
    await openDialog("privacy");
    editor().commands.insertContent("We keep your name.");
    await flushPromises();
    expect(legalService.save).not.toHaveBeenCalled();

    await submit();

    expect(legalService.save).toHaveBeenCalledWith("privacy", "<p>We keep your name.</p>", null);
    expect(useWorkspaceStore().hasPrivacyNotice).toBe(true);
    expect(useWorkspaceStore().hasTerms).toBe(false);
    expect(success).toHaveBeenCalledWith("Privacy notice published");
    expect(document.querySelector("[data-testid=legal-dialog]")).toBeNull();
  });

  it("asks for a text when there is nothing to publish", async () => {
    await mountSection([]);
    await openDialog("terms");
    await submit();
    expect(inDialog("legal-error")!.textContent).toContain("Write or paste the text first.");
    expect(legalService.save).not.toHaveBeenCalled();
  });

  it("removes the page when the text is emptied, and says so before", async () => {
    await mountSection([privacy]);
    vi.mocked(legalService.save).mockResolvedValue([]);
    await openDialog("privacy");
    expect(inDialog("legal-submit")!.textContent).toContain("Save and publish");
    editor().commands.clearContent(true);
    await flushPromises();
    expect(inDialog("legal-submit")!.textContent).toContain("Remove");
    expect(inDialog("legal-removes")).not.toBeNull();

    await submit();

    expect(legalService.save).toHaveBeenCalledWith("privacy", null, privacy.changedAt); // which text it started from
    expect(useWorkspaceStore().hasPrivacyNotice).toBe(false);
    expect(success).toHaveBeenCalledWith("Privacy notice removed");
  });

  it("treats a text of only spaces as none, so it never says published when the page goes away", async () => {
    await mountSection([privacy]);
    vi.mocked(legalService.save).mockResolvedValue([]);
    await openDialog("privacy");
    editor().commands.setContent("<h2> </h2><p>&nbsp; </p><ul><li><p></p></li></ul>", { emitUpdate: true });
    await flushPromises();
    expect(inDialog("legal-submit")!.textContent).toContain("Remove");
    await submit();
    expect(legalService.save).toHaveBeenCalledWith("privacy", null, privacy.changedAt);
    expect(success).toHaveBeenCalledWith("Privacy notice removed");
  });

  it("keeps the text in the dialog when saving fails", async () => {
    await mountSection([]);
    vi.mocked(legalService.save).mockRejectedValue(refused(409, "LEGAL_TEXT_CHANGED", "Someone else changed this text just now."));
    await openDialog("privacy");
    editor().commands.insertContent("Mine");
    await flushPromises();
    await submit();
    expect(document.querySelector("[data-testid=legal-dialog]")!.textContent).toContain("Someone else changed this text just now.");
    expect(editor().getText()).toBe("Mine");
  });

  it("pastes a table as lines, and has no images or checklists", async () => {
    await mountSection([]);
    await openDialog("privacy");
    paste('<h2>Data</h2><table><tr><th>What</th><th>How long</th></tr><tr><td>Name</td><td>1 year</td></tr></table><p>End<img src="https://example.test/a.png"></p>');
    await flushPromises();
    const html = editor().getHTML();
    expect(html).toContain("<p><strong>What</strong><br><strong>How long</strong></p><p>Name<br>1 year</p>");
    expect(html).toContain("<h2>Data</h2>");
    expect(html).not.toContain("<img");
    expect(document.querySelector("[data-testid=legal-dialog] [aria-label=Checklist]")).toBeNull();
  });
});
