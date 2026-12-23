import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { AxiosError, AxiosHeaders, type InternalAxiosRequestConfig } from "axios";
import { routes } from "@/router";
import { useWorkspaceStore } from "@/stores/workspace";
import LoginView from "@/views/LoginView.vue";
import { authService } from "@/services/auth";

vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));

const me = { id: "1", email: "a@example.test", displayName: "Ann", workspaceRole: "Member" as const, workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true };

function apiError(status: number, code: string, message: string) {
  const config = { headers: new AxiosHeaders() } as InternalAxiosRequestConfig;
  return new AxiosError("fail", "ERR", config, {}, { status, data: { code, message }, statusText: "", headers: {}, config });
}

async function mountAt(path: string) {
  const pinia = createPinia();
  setActivePinia(pinia);
  useWorkspaceStore().googleSignIn = false;
  const router = createRouter({ history: createMemoryHistory(), routes });
  await router.push(path);
  const wrapper = mount(LoginView, { global: { plugins: [pinia, router] } });
  return { wrapper, router };
}

async function fill(wrapper: Awaited<ReturnType<typeof mountAt>>["wrapper"], email: string, password: string) {
  await wrapper.find("#email").setValue(email);
  await wrapper.find("#password").setValue(password);
  await wrapper.find("form").trigger("submit");
  await flushPromises();
}

describe("LoginView", () => {
  beforeEach(() => vi.resetAllMocks());

  it("signs in and continues to the page the user wanted", async () => {
    vi.mocked(authService.login).mockResolvedValue(me);
    const { wrapper, router } = await mountAt("/login?redirect=/settings/notifications");

    await fill(wrapper, " a@example.test ", "pw");

    expect(authService.login).toHaveBeenCalledWith("a@example.test", "pw");
    await vi.waitFor(() => expect(router.currentRoute.value.path).toBe("/settings/notifications"));
  });

  it("never redirects off-site", async () => {
    vi.mocked(authService.login).mockResolvedValue(me);
    const { wrapper, router } = await mountAt("/login?redirect=//evil.example");

    await fill(wrapper, "a@example.test", "pw");

    await vi.waitFor(() => expect(router.currentRoute.value.path).toBe("/"));
  });

  it("shows the server's message for wrong credentials and stays", async () => {
    vi.mocked(authService.login).mockRejectedValue(apiError(401, "INVALID_CREDENTIALS", "Email or password is incorrect."));
    const { wrapper, router } = await mountAt("/login");

    await fill(wrapper, "a@example.test", "nope");

    expect(wrapper.get("[data-testid=login-error]").text()).toBe("Email or password is incorrect.");
    expect(router.currentRoute.value.name).toBe("login");
  });

  it("checks for empty fields before calling the server", async () => {
    const { wrapper } = await mountAt("/login");

    await fill(wrapper, "", "");

    expect(authService.login).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("Enter your email.");
    expect(wrapper.text()).toContain("Enter your password.");
  });

  it("disables the button while signing in", async () => {
    let resolve!: (v: typeof me) => void;
    vi.mocked(authService.login).mockReturnValue(new Promise((r) => (resolve = r)));
    const { wrapper } = await mountAt("/login");

    await wrapper.find("#email").setValue("a@example.test");
    await wrapper.find("#password").setValue("pw");
    await wrapper.find("form").trigger("submit");

    expect(wrapper.get("[data-testid=login-submit]").attributes("disabled")).toBeDefined();
    resolve(me);
    await flushPromises();
  });
});

describe("LoginView password field (#113)", () => {
  it("shows the typed password on request and still signs in with it", async () => {
    vi.mocked(authService.login).mockResolvedValue(me);
    const { wrapper } = await mountAt("/login");
    await fill(wrapper, "ann@example.test", "my-long-password");
    await wrapper.find("[data-testid=password-toggle]").trigger("click");
    expect(wrapper.find("#password").attributes("type")).toBe("text");
    expect((wrapper.find("#password").element as HTMLInputElement).value).toBe("my-long-password");
    await wrapper.find("form").trigger("submit");
    await flushPromises();
    expect(authService.login).toHaveBeenCalledWith("ann@example.test", "my-long-password");
  });
});
