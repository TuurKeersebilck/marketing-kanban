import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount, RouterLinkStub } from "@vue/test-utils";
import { AxiosError, AxiosHeaders } from "axios";
import { createPinia, setActivePinia } from "pinia";
import AuthCard from "@/components/auth/AuthCard.vue";
import LegalView from "@/views/LegalView.vue";
import { routes } from "@/router";
import { legalService } from "@/services/legal";
import { useWorkspaceStore } from "@/stores/workspace";

vi.mock("@/services/legal", async (orig) => ({
  ...(await orig<typeof import("@/services/legal")>()),
  legalService: { get: vi.fn(), all: vi.fn(), save: vi.fn() },
}));

/** As axios rejects when the server answers with an error. */
function refused(status: number, code: string, message: string) {
  const config = { headers: new AxiosHeaders() };
  return new AxiosError("Request failed", "ERR_BAD_REQUEST", config, {}, { status, statusText: "", headers: {}, config, data: { code, message } });
}

const stubs = { global: { stubs: { RouterLink: RouterLinkStub } } };

describe("the privacy notice and terms pages (#239)", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    setActivePinia(createPinia());
    useWorkspaceStore().name = "Acme";
  });

  it("can be read without signing in", () => {
    for (const path of ["/privacy", "/terms"]) expect(routes.find((r) => r.path === path)?.meta?.public).toBe(true);
  });

  it("shows the text and when it was last changed", async () => {
    vi.mocked(legalService.get).mockResolvedValue({ kind: "Privacy", body: "<h2>What we keep</h2>", changedAt: "2026-12-20T10:00:00Z" });
    const w = mount(LegalView, { props: { kind: "privacy" }, ...stubs });
    await flushPromises();
    expect(legalService.get).toHaveBeenCalledWith("privacy");
    expect(w.get("[data-testid=legal-title]").text()).toBe("Privacy notice");
    expect(w.get("[data-testid=legal-body]").html()).toContain("<h2>What we keep</h2>");
    expect(w.get("[data-testid=legal-changed]").text()).toMatch(/2026/);
    expect(w.get("[data-testid=legal-home]").text()).toBe("Sign in");
  });

  it("says so when there is none, and offers to try again on any other error", async () => {
    vi.mocked(legalService.get).mockRejectedValueOnce(refused(404, "LEGAL_TEXT_NOT_FOUND", "There is no such text here."));
    const w = mount(LegalView, { props: { kind: "terms" }, ...stubs });
    await flushPromises();
    expect(w.get("[data-testid=empty-state]").text()).toContain("No terms of use here");

    vi.mocked(legalService.get).mockRejectedValueOnce(refused(500, "INTERNAL_ERROR", "Something broke."));
    await w.setProps({ kind: "privacy" });
    await flushPromises();
    expect(w.get("[data-testid=error-state]").text()).toContain("Something broke.");
  });

  it("is linked under the sign-in, invitation and password forms, in a new tab, only when it exists", async () => {
    const w = mount(AuthCard, { props: { title: "Join" }, ...stubs });
    expect(w.find("[data-testid=legal-links]").exists()).toBe(false);

    useWorkspaceStore().setLegal(false, true);
    await flushPromises();
    const links = w.get("[data-testid=legal-links]").findAll("a");
    expect(links.map((a) => a.attributes("href"))).toEqual(["/terms"]);
    // The token of an invitation is gone from the address by now: leaving the page would lose it.
    expect(links[0]!.attributes("target")).toBe("_blank");
  });
});
