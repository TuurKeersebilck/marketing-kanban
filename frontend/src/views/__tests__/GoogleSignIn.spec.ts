import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { AxiosError, AxiosHeaders, type InternalAxiosRequestConfig } from "axios";
import type { Component } from "vue";
import { routes } from "@/router";
import { browser } from "@/router/guards";
import { useWorkspaceStore } from "@/stores/workspace";
import { useAuthStore } from "@/stores/auth";
import { authService } from "@/services/auth";
import { inviteService } from "@/services/invites";
import { workspaceService, type SignInMethod } from "@/services/workspace";
import InviteUserDialog from "@/components/settings/InviteUserDialog.vue";
import LoginView from "@/views/LoginView.vue";
import AcceptInviteView from "@/views/AcceptInviteView.vue";
import AccountView from "@/views/AccountView.vue";
import ConnectAccountView from "@/views/ConnectAccountView.vue";
import ConnectLinkView from "@/views/ConnectLinkView.vue";
import ForgotPasswordView from "@/views/ForgotPasswordView.vue";
import ResetPasswordView from "@/views/ResetPasswordView.vue";

vi.mock("@/services/auth", async (orig) => ({
  ...(await orig<typeof import("@/services/auth")>()),
  authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn(), startGoogle: vi.fn(), connectLink: vi.fn() },
}));
vi.mock("@/services/invites", () => ({ inviteService: { lookup: vi.fn(), accept: vi.fn() } }));
vi.mock("@/services/workspace", async (orig) => ({
  ...(await orig<typeof import("@/services/workspace")>()),
  workspaceService: { info: vi.fn() },
}));

const GOOGLE = "https://accounts.google.com/o/oauth2/v2/auth?state=x";

function apiError(status: number, code: string, message: string) {
  const config = { headers: new AxiosHeaders() } as InternalAxiosRequestConfig;
  return new AxiosError("fail", "ERR", config, {}, { status, data: { code, message }, statusText: "", headers: {}, config });
}

async function mountAt(view: Component, path: string, method: SignInMethod | null = "Google") {
  const pinia = createPinia();
  setActivePinia(pinia);
  useWorkspaceStore().signInMethod = method;
  useAuthStore().user = {
    id: "1", email: "ann@example.test", displayName: "Ann", workspaceRole: "Member", workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null,
  };
  useAuthStore().checked = true;
  if (view !== AccountView) useAuthStore().user = null;
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push(path);
  const wrapper = mount(view, { global: { plugins: [pinia, router] } });
  await flushPromises();
  return wrapper;
}

const click = async (wrapper: Awaited<ReturnType<typeof mountAt>>) => {
  await wrapper.get("[data-testid=google-button]").trigger("click");
  await flushPromises();
};

beforeEach(() => {
  vi.resetAllMocks();
  vi.spyOn(browser, "assign").mockImplementation(() => {});
  vi.mocked(authService.startGoogle).mockResolvedValue(GOOGLE);
  vi.mocked(inviteService.lookup).mockResolvedValue({ email: "ann@example.test", workspaceName: "W", workspaceRole: "Member", boards: ["Marketing"] });
});

describe("signing in with Google (#200)", () => {
  it("goes to Google and remembers where the person was going", async () => {
    const wrapper = await mountAt(LoginView, "/login?redirect=/b/MKT");
    expect(wrapper.find("#password").exists()).toBe(false);
    await click(wrapper);
    expect(authService.startGoogle).toHaveBeenCalledWith({ flow: "Login", returnTo: "/b/MKT", chooseAccount: false });
    expect(browser.assign).toHaveBeenCalledWith(GOOGLE);
    // Until the browser has left, another click does nothing.
    await click(wrapper);
    expect(authService.startGoogle).toHaveBeenCalledTimes(1);
  });

  it("drops a destination on another site", async () => {
    await click(await mountAt(LoginView, "/login?redirect=//evil.example"));
    expect(authService.startGoogle).toHaveBeenCalledWith(expect.objectContaining({ returnTo: "/" }));
  });

  it("explains a refusal and then lets the person choose another account", async () => {
    const wrapper = await mountAt(LoginView, "/login?error=GOOGLE_NO_ACCESS");
    expect(wrapper.get("[data-testid=google-error]").text()).toContain("Ask a workspace admin to invite you");
    expect(wrapper.get("[data-testid=google-button]").text()).toBe("Choose another Google account");
    await click(wrapper);
    expect(authService.startGoogle).toHaveBeenCalledWith(expect.objectContaining({ chooseAccount: true }));
  });

  it.each(["<b>call 0900-SCAM</b>", "constructor", "__proto__"])("never shows text from the address: %s", async (code) => {
    const wrapper = await mountAt(LoginView, `/login?error=${encodeURIComponent(code)}`);
    expect(wrapper.get("[data-testid=google-error]").text()).toContain("Signing in with Google didn't work");
    expect(wrapper.html()).not.toContain("SCAM");
  });

  it("shows a server error and can be tried again", async () => {
    vi.mocked(authService.startGoogle).mockRejectedValueOnce(apiError(429, "TOO_MANY_ATTEMPTS", "Too many attempts."));
    const wrapper = await mountAt(LoginView, "/login");
    await click(wrapper);
    expect(wrapper.get("[data-testid=google-error]").text()).toBe("Too many attempts.");
    expect(browser.assign).not.toHaveBeenCalled();
    await click(wrapper);
    expect(browser.assign).toHaveBeenCalledWith(GOOGLE);
  });

  it("works again after coming back with the browser's Back button", async () => {
    const wrapper = await mountAt(LoginView, "/login");
    await click(wrapper);
    window.dispatchEvent(Object.assign(new Event("pageshow"), { persisted: true }));
    await flushPromises();
    expect(wrapper.get("[data-testid=google-button]").attributes("disabled")).toBeUndefined();
  });
});

describe("the sign-in method", () => {
  it("shows neither form until it is known, and offers a retry when that fails", async () => {
    const wrapper = await mountAt(LoginView, "/login", null);
    expect(wrapper.find("form").exists()).toBe(false);
    expect(wrapper.find("[data-testid=google-button]").exists()).toBe(false);

    vi.mocked(workspaceService.info).mockRejectedValueOnce(new Error("down"));
    await useWorkspaceStore().loadInfo();
    await flushPromises();
    vi.mocked(workspaceService.info).mockResolvedValue({ name: "W", logoUrl: null, signInMethod: "Google" });
    await wrapper.findAll("button").find((b) => /again|retry/i.test(b.text()))!.trigger("click");
    await flushPromises();
    expect(wrapper.find("[data-testid=google-button]").exists()).toBe(true);
  });

  it.each([
    [ForgotPasswordView, "/forgot-password", "Google"],
    [ResetPasswordView, "/reset-password#t", "Google"],
    [ConnectLinkView, "/connect-link", "Password"],
    [ConnectAccountView, "/connect-account#t", "Password"],
  ] as const)("a page of the other method sends people to sign in (%#)", async (view, path, method) => {
    const wrapper = await mountAt(view, path, method);
    expect(wrapper.find("[data-testid=other-method]").exists()).toBe(true);
    expect(wrapper.find("form").exists()).toBe(false);
    expect(wrapper.find("[data-testid=google-button]").exists()).toBe(false);
  });

  it("the profile has a password section only with passwords", async () => {
    const google = await mountAt(AccountView, "/settings/account");
    expect(google.find("[data-testid=account-password]").exists()).toBe(false);
    expect(google.find("[data-testid=account-google]").exists()).toBe(true);
    const password = await mountAt(AccountView, "/settings/account", "Password");
    expect(password.find("[data-testid=account-password]").exists()).toBe(true);
    expect(password.find("[data-testid=account-google]").exists()).toBe(false);
  });

  it("the profile asks again when the method didn't load with the app", async () => {
    vi.mocked(workspaceService.info).mockResolvedValue({ name: "W", logoUrl: null, signInMethod: "Password" });
    const wrapper = await mountAt(AccountView, "/settings/account", null);
    expect(wrapper.find("[data-testid=account-password]").exists()).toBe(true);
  });
});

describe("invitations with Google", () => {
  it.each([["Google", "sign in with the Google account"], ["Password", "choose a name and password"]] as const)("the invite dialog says what happens with %s", async (method, text) => {
    setActivePinia(createPinia());
    useWorkspaceStore().signInMethod = method;
    const dialog = mount(InviteUserDialog, { props: { open: true }, attachTo: document.body });
    await flushPromises();
    expect(document.body.textContent).toContain(text);
    dialog.unmount();
  });

  it("needs no name or password", async () => {
    const wrapper = await mountAt(AcceptInviteView, "/invite#tok");
    expect(wrapper.text()).toContain("You'll get access to Marketing.");
    expect(wrapper.find("input").exists()).toBe(false);
    await click(wrapper);
    expect(authService.startGoogle).toHaveBeenCalledWith({ flow: "Invite", token: "tok", chooseAccount: false });
  });

  it("keeps the link working when Back loads the page afresh", async () => {
    window.history.replaceState(null, "", "/invite");
    const wrapper = await mountAt(AcceptInviteView, "/invite#tok");
    expect(window.location.hash).toBe("");
    await click(wrapper);
    expect(window.location.hash).toBe("#tok");
    window.dispatchEvent(Object.assign(new Event("pageshow"), { persisted: true }));
    expect(window.location.hash).toBe("");
  });

  it("after the wrong account it names the right one, and the link still works", async () => {
    const wrapper = await mountAt(AcceptInviteView, "/invite?error=GOOGLE_ACCOUNT_MISMATCH#tok");
    expect(wrapper.get("[data-testid=google-error]").text()).toContain("This link is for ann@example.test");
    await click(wrapper);
    expect(authService.startGoogle).toHaveBeenCalledWith({ flow: "Invite", token: "tok", chooseAccount: true });
  });
});

describe("connecting an existing account", () => {
  it("asks for the link with the same answer for every address", async () => {
    vi.mocked(authService.connectLink).mockResolvedValue();
    const wrapper = await mountAt(ConnectLinkView, "/connect-link");
    await wrapper.get("#email").setValue(" ann@example.test ");
    await wrapper.get("form").trigger("submit");
    await flushPromises();
    expect(authService.connectLink).toHaveBeenCalledWith("ann@example.test");
    expect(wrapper.get("[data-testid=connect-sent]").text()).toContain("If ann@example.test has an account");
  });

  it("starts with the link's token", async () => {
    await click(await mountAt(ConnectAccountView, "/connect-account#tok"));
    expect(authService.startGoogle).toHaveBeenCalledWith({ flow: "Connect", token: "tok", chooseAccount: false });
  });

  it.each(["/connect-account", "/connect-account?error=CONNECT_LINK_INVALID#tok"])("offers a new link when this one is no good: %s", async (path) => {
    const wrapper = await mountAt(ConnectAccountView, path);
    expect(wrapper.get("[data-testid=connect-invalid]").text()).toContain("Ask for a new link");
  });
});
