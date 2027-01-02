import { beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { createMemoryHistory, createRouter } from "vue-router";
import { routes } from "@/router";
import { installAuthGuard, loginUrl, safeRedirect } from "@/router/guards";
import { browser } from "@/lib/browser";
import { authService } from "@/services/auth";
import { api, resetUnauthorizedHandler } from "@/services/api";
import { AxiosError, AxiosHeaders, type InternalAxiosRequestConfig } from "axios";
import { useAuthStore } from "@/stores/auth";
import { boardService } from "@/services/boards";
import { myTasksService } from "@/services/myTasks";
import { queryClient } from "@/lib/queryClient";

vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));
// The early data requests of Home and My tasks (#166).
vi.mock("@/services/boards", async (orig) => {
  const service = { overview: vi.fn() };
  return {
    ...(await orig<typeof import("@/services/boards")>()),
    boardService: service,
    boardOverviewQuery: { queryKey: ["boards", "overview"], queryFn: () => service.overview() },
  };
});
vi.mock("@/services/myTasks", () => {
  const service = { get: vi.fn() };
  return { myTasksService: service, myTasksQuery: { queryKey: ["me", "tasks"], queryFn: () => service.get() } };
});

const me = { id: "1", email: "a@example.test", displayName: "Ann", workspaceRole: "Member" as const, workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true };

/** The server says: not signed in. */
const notSignedIn = () => new AxiosError("fail", "ERR", undefined, {}, { status: 401, data: {}, statusText: "", headers: {}, config: { headers: new AxiosHeaders() } });

function makeRouter() {
  const router = createRouter({ history: createMemoryHistory(), routes });
  installAuthGuard(router);
  return router;
}

describe("auth guard", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.resetAllMocks();
    resetUnauthorizedHandler();
    queryClient.clear();
    vi.mocked(boardService.overview).mockResolvedValue([]);
    vi.mocked(myTasksService.get).mockResolvedValue({ boards: [], tickets: [] });
  });

  it("starts Home's data as soon as the user is known, and nothing for someone signed out (#166)", async () => {
    vi.mocked(authService.me).mockRejectedValueOnce(new Error("401"));
    const signedOut = makeRouter();
    await signedOut.push("/");
    expect(boardService.overview).not.toHaveBeenCalled();
    expect(myTasksService.get).not.toHaveBeenCalled();

    setActivePinia(createPinia());
    vi.mocked(authService.me).mockResolvedValue(me);
    const router = makeRouter();
    await router.push("/");
    expect(boardService.overview).toHaveBeenCalledOnce();
    expect(myTasksService.get).toHaveBeenCalledOnce();
  });

  it("a failing early request doesn't stop the navigation: the page shows the error itself (#166)", async () => {
    vi.mocked(authService.me).mockResolvedValue(me);
    vi.mocked(myTasksService.get).mockRejectedValue(new Error("down"));
    const router = makeRouter();
    await router.push("/my-tasks");
    expect(router.currentRoute.value.path).toBe("/my-tasks");
  });

  it("sends a signed-out user to login and remembers the page", async () => {
    vi.mocked(authService.me).mockRejectedValue(new Error("401"));
    const router = makeRouter();

    await router.push("/settings/notifications");

    expect(router.currentRoute.value.name).toBe("login");
    expect(router.currentRoute.value.query.redirect).toBe("/settings/notifications");
  });

  it("lets a signed-in user through and keeps them off the login page", async () => {
    vi.mocked(authService.me).mockResolvedValue(me);
    const router = makeRouter();

    await router.push("/settings/notifications");
    expect(router.currentRoute.value.path).toBe("/settings/notifications");

    await router.push("/login?redirect=/settings/notifications");
    expect(router.currentRoute.value.path).toBe("/settings/notifications");
  });

  it("sends members from Settings to their account", async () => {
    vi.mocked(authService.me).mockResolvedValue(me);
    const router = makeRouter();
    await router.push("/settings");
    expect(router.currentRoute.value.path).toBe("/settings/account");
  });

  it("sends admins from Settings to the workspace's General page (#164)", async () => {
    vi.mocked(authService.me).mockResolvedValue({ ...me, workspaceRole: "Admin", workspacePermissions: ["WorkspaceManageSettings"] });
    const router = makeRouter();
    await router.push("/settings");
    expect(router.currentRoute.value.path).toBe("/settings/workspace");
  });

  it("opens the workspace AI assistants page with only the users permission, for the list of connections (#164)", async () => {
    vi.mocked(authService.me).mockResolvedValue({ ...me, workspacePermissions: ["WorkspaceManageUsers"] });
    const router = makeRouter();
    await router.push("/settings/workspace/assistants");
    expect(router.currentRoute.value.path).toBe("/settings/workspace/assistants");
  });

  it.each(["/settings/workspace", "/settings/workspace/notifications", "/settings/workspace/assistants"])(
    "sends members from the workspace page %s to their own profile (#164)",
    async (path) => {
      vi.mocked(authService.me).mockResolvedValue(me);
      const router = makeRouter();
      await router.push(path);
      expect(router.currentRoute.value.path).toBe("/settings/account");
    },
  );

  it("asks the server only once per page load", async () => {
    vi.mocked(authService.me).mockResolvedValue(me);
    const router = makeRouter();

    await router.push("/settings/notifications");
    await router.push("/");

    expect(authService.me).toHaveBeenCalledTimes(1);
  });

  it("a 401 from any API call signs out and reloads into login", async () => {
    const assign = vi.spyOn(browser, "assign").mockImplementation(() => {});
    vi.mocked(authService.me).mockResolvedValue(me);
    const router = makeRouter();
    await router.push("/settings/notifications");
    vi.mocked(authService.me).mockRejectedValue(notSignedIn());
    api.defaults.adapter = (config: InternalAxiosRequestConfig) =>
      Promise.reject(new AxiosError("fail", "ERR", config, {}, {
        status: 401, data: {}, statusText: "", headers: {}, config: { ...config, headers: new AxiosHeaders() },
      }));

    await api.get("/boards").catch(() => {});

    expect(useAuthStore().user).toBeNull();
    expect(assign).toHaveBeenCalledWith("/login?redirect=%2Fsettings%2Fnotifications");
  });

  it.each([
    ["the same person: stays, and sends it again", me.id, 2],
    ["someone else: never sends it as them", "2", 1],
  ])("a 401 while this browser has another session by now, of %s (#279)", async (_, id, times) => {
    const assign = vi.spyOn(browser, "assign").mockClear().mockImplementation(() => {});
    vi.mocked(authService.me).mockResolvedValue(me);
    const router = makeRouter();
    await router.push("/settings/notifications");
    vi.mocked(authService.me).mockResolvedValue({ ...me, id });
    let sent = 0;
    api.defaults.adapter = (config: InternalAxiosRequestConfig) => {
      const response = { status: ++sent === 1 ? 401 : 200, data: {}, statusText: "", headers: {}, config };
      return sent === 1 ? Promise.reject(new AxiosError("fail", "ERR", config, {}, response)) : Promise.resolve(response);
    };

    await api.post("/tickets/1/comments", { body: "Hello" }).catch(() => {});

    expect(sent).toBe(times);
    expect(assign).toHaveBeenCalledTimes(times === 2 ? 0 : 1);
    expect(useAuthStore().isSignedIn).toBe(times === 2);
  });

  it.each([
    ["no connection", new AxiosError("Network Error", "ERR_NETWORK")],
    ["a server that is restarting", new AxiosError("fail", "ERR", undefined, {}, { status: 502, data: "", statusText: "", headers: {}, config: { headers: new AxiosHeaders() } })],
  ])("a 401 while it can't be asked who is signed in, with %s: nobody is sent away (#279)", async (_, problem) => {
    const assign = vi.spyOn(browser, "assign").mockClear().mockImplementation(() => {});
    vi.mocked(authService.me).mockResolvedValue(me);
    const router = makeRouter();
    await router.push("/settings/notifications");
    vi.mocked(authService.me).mockRejectedValue(problem);
    let sent = 0;
    api.defaults.adapter = (config: InternalAxiosRequestConfig) => {
      sent++;
      return Promise.reject(new AxiosError("fail", "ERR", config, {}, { status: 401, data: {}, statusText: "", headers: {}, config }));
    };

    await expect(api.post("/tickets/1/comments", { body: "Hello" })).rejects.toMatchObject({ response: { status: 401 } });

    expect(sent).toBe(1);
    expect(assign).not.toHaveBeenCalled();
    expect(useAuthStore().isSignedIn).toBe(true);
  });

  it("a 401 on the page of an emailed link never keeps that link", async () => {
    const assign = vi.spyOn(browser, "assign").mockImplementation(() => {});
    vi.mocked(authService.me).mockResolvedValue(me);
    const router = makeRouter();
    await router.push("/reset-password#used-token");
    expect(router.currentRoute.value.name).toBe("reset-password");
    vi.mocked(authService.me).mockRejectedValue(notSignedIn());
    api.defaults.adapter = (config: InternalAxiosRequestConfig) =>
      Promise.reject(new AxiosError("fail", "ERR", config, {}, {
        status: 401, data: {}, statusText: "", headers: {}, config: { ...config, headers: new AxiosHeaders() },
      }));

    await api.get("/boards").catch(() => {});

    expect(assign).toHaveBeenLastCalledWith("/login");
  });

  it("loginUrl leaves out the home page", () => {
    expect(loginUrl("/")).toBe("/login");
    expect(loginUrl()).toBe("/login");
  });
});

describe("safeRedirect", () => {
  it.each([
    ["/boards/MKT", "/boards/MKT"],
    ["//evil.example", "/"],
    ["/\\evil.example", "/"],
    ["https://evil.example", "/"],
    [undefined, "/"],
    [["/a"], "/"],
  ])("%s -> %s", (input, expected) => {
    expect(safeRedirect(input)).toBe(expected);
  });
});
