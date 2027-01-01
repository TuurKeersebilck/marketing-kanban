import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { AxiosError, AxiosHeaders, type InternalAxiosRequestConfig } from "axios";
import type { Component } from "vue";
import { routes } from "@/router";
import { useWorkspaceStore } from "@/stores/workspace";
import AcceptInviteView from "@/views/AcceptInviteView.vue";
import ForgotPasswordView from "@/views/ForgotPasswordView.vue";
import ResetPasswordView from "@/views/ResetPasswordView.vue";
import { authService } from "@/services/auth";
import { inviteService } from "@/services/invites";
import { browser } from "@/lib/browser";

vi.mock("@/services/auth", async (orig) => ({
  ...(await orig<typeof import("@/services/auth")>()),
  authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn(), forgotPassword: vi.fn(), resetPassword: vi.fn() },
}));
vi.mock("@/services/invites", () => ({ inviteService: { lookup: vi.fn(), accept: vi.fn(), inviteToWorkspace: vi.fn() } }));

function apiError(status: number, code: string, message: string, errors?: Record<string, string[]>) {
  const config = { headers: new AxiosHeaders() } as InternalAxiosRequestConfig;
  return new AxiosError("fail", "ERR", config, {}, {
    status, data: { code, message, errors }, statusText: "", headers: {}, config,
  });
}

async function mountAt(view: Component, path: string) {
  const pinia = createPinia();
  setActivePinia(pinia);
  useWorkspaceStore().googleSignIn = false;
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push(path);
  const wrapper = mount(view, { global: { plugins: [pinia, router] } });
  await flushPromises();
  return { wrapper, router };
}

const me = { id: "1", email: "new@example.test", displayName: "New", workspaceRole: "Member" as const, workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true };

describe("AcceptInviteView", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.spyOn(browser, "assign").mockImplementation(() => {});
  });

  it("reads the token from the fragment, shows the boards and creates the account", async () => {
    vi.mocked(inviteService.lookup).mockResolvedValue({ email: "new@example.test", workspaceName: "W", workspaceRole: "Member", boards: ["MKT board"] });
    vi.mocked(inviteService.accept).mockResolvedValue(me);
    const { wrapper } = await mountAt(AcceptInviteView, "/invite#tok123");

    expect(inviteService.lookup).toHaveBeenCalledWith("tok123");
    expect(wrapper.find("[data-testid=invite-boards]").text()).toContain("MKT board");

    await wrapper.find("#name").setValue("  New Person ");
    await wrapper.find("#password").setValue("a good long password");
    await wrapper.find("#confirm").setValue("a good long password");
    await wrapper.find("form").trigger("submit");
    await flushPromises();

    expect(inviteService.accept).toHaveBeenCalledWith("tok123", "New Person", "a good long password");
    expect(browser.assign).toHaveBeenCalledWith("/");
  });

  it("checks the form before sending", async () => {
    vi.mocked(inviteService.lookup).mockResolvedValue({ email: "new@example.test", workspaceName: "W", workspaceRole: "Member", boards: [] });
    const { wrapper } = await mountAt(AcceptInviteView, "/invite#tok123");

    await wrapper.find("#name").setValue("New");
    await wrapper.find("#password").setValue("a good long password");
    await wrapper.find("#confirm").setValue("something else entirely");
    await wrapper.find("form").trigger("submit");
    await flushPromises();

    expect(wrapper.text()).toContain("The passwords don't match.");
    expect(inviteService.accept).not.toHaveBeenCalled();
  });

  it("explains an invalid or expired link", async () => {
    vi.mocked(inviteService.lookup).mockRejectedValue(
      apiError(400, "INVITE_INVALID", "This invitation link is invalid or has expired. Ask for a new one."),
    );
    const { wrapper } = await mountAt(AcceptInviteView, "/invite#old");

    expect(wrapper.find("[data-testid=invite-invalid]").text()).toContain("invalid or has expired");
    expect(wrapper.find("form").exists()).toBe(false);
  });

  it("shows loading, not the invalid-link panel, while the link is checked", async () => {
    vi.mocked(inviteService.lookup).mockReturnValue(new Promise(() => {}));
    const pinia = createPinia();
    setActivePinia(pinia);
    const router = createRouter({ history: createMemoryHistory(), routes });
    await router.push("/invite#tok123");

    const wrapper = mount(AcceptInviteView, { global: { plugins: [pinia, router] } });

    expect(wrapper.find("[data-testid=invite-invalid]").exists()).toBe(false);
  });

  it("without a token it doesn't call the server", async () => {
    const { wrapper } = await mountAt(AcceptInviteView, "/invite");

    expect(inviteService.lookup).not.toHaveBeenCalled();
    expect(wrapper.find("[data-testid=invite-invalid]").exists()).toBe(true);
  });
});

describe("ForgotPasswordView", () => {
  beforeEach(() => vi.resetAllMocks());

  it("shows the same neutral confirmation for every address", async () => {
    vi.mocked(authService.forgotPassword).mockResolvedValue();
    const { wrapper } = await mountAt(ForgotPasswordView, "/forgot-password");

    await wrapper.find("#email").setValue(" someone@example.test ");
    await wrapper.find("form").trigger("submit");
    await flushPromises();

    expect(authService.forgotPassword).toHaveBeenCalledWith("someone@example.test");
    expect(wrapper.find("[data-testid=forgot-sent]").text()).toContain("If someone@example.test has an account");
  });
});

describe("ResetPasswordView", () => {
  beforeEach(() => vi.resetAllMocks());

  async function submit(path: string, password = "a brand new password") {
    const view = await mountAt(ResetPasswordView, path);
    await view.wrapper.find("#password").setValue(password);
    await view.wrapper.find("#confirm").setValue(password);
    await view.wrapper.find("form").trigger("submit");
    await flushPromises();
    return view;
  }

  it("saves the new password with the token from the fragment", async () => {
    vi.mocked(authService.resetPassword).mockResolvedValue({ disconnectedAssistants: 0, calendarFeedEnded: false });
    const { wrapper } = await submit("/reset-password#tok456");

    expect(authService.resetPassword).toHaveBeenCalledWith("tok456", "a brand new password");
    expect(wrapper.find("[data-testid=reset-done]").exists()).toBe(true);
    expect(wrapper.find("[data-testid=reset-ended]").exists()).toBe(false);
  });

  it("says when connected AI assistants were disconnected too (#178)", async () => {
    vi.mocked(authService.resetPassword).mockResolvedValue({ disconnectedAssistants: 2, calendarFeedEnded: false });
    const { wrapper } = await submit("/reset-password#tok456");

    expect(wrapper.get("[data-testid=reset-ended]").text()).toBe(
      "Your 2 connected AI assistants were disconnected too: connect them again under Settings, AI assistants.",
    );
  });

  it("says when the calendar feed was turned off too (#260)", async () => {
    vi.mocked(authService.resetPassword).mockResolvedValue({ disconnectedAssistants: 1, calendarFeedEnded: true });
    const { wrapper } = await submit("/reset-password#tok456");

    expect(wrapper.get("[data-testid=reset-ended]").text()).toBe(
      "Your connected AI assistant was disconnected too: connect it again under Settings, AI assistants. "
      + "Your calendar feed was turned off too: turn it on again under Settings, Calendar feed, and add the new address to your calendar.",
    );
  });

  it("offers a new link when the token is no longer valid", async () => {
    vi.mocked(authService.resetPassword).mockRejectedValue(
      apiError(400, "RESET_TOKEN_INVALID", "This reset link is invalid or has expired. Ask for a new one."),
    );
    const { wrapper } = await submit("/reset-password#used");

    expect(wrapper.text()).toContain("invalid or has expired");
    expect(wrapper.find("a[href='/forgot-password']").exists()).toBe(true);
  });

  it("shows a password rule from the server next to the field", async () => {
    vi.mocked(authService.resetPassword).mockRejectedValue(
      apiError(400, "VALIDATION_FAILED", "Some fields are invalid.", { password: ["Use at most 128 characters."] }),
    );
    const { wrapper } = await submit("/reset-password#tok");

    expect(wrapper.text()).toContain("Use at most 128 characters.");
    expect(wrapper.find("[role=alert]").exists()).toBe(false);
  });
});
