import { AxiosError, AxiosHeaders, type InternalAxiosRequestConfig } from "axios";
import { afterEach, describe, expect, it, vi } from "vitest";
import { api, isAuthEndpoint, resetUnauthorizedHandler, setUnauthorizedHandler } from "@/services/api";

/** Makes every request through `api` fail with the given status, without a network. */
function respondWith(status: number) {
  api.defaults.adapter = (config: InternalAxiosRequestConfig) =>
    Promise.reject(
      new AxiosError("fail", "ERR_BAD_REQUEST", config, {}, {
        status,
        data: { code: "X", message: "x" },
        statusText: "",
        headers: {},
        config: { ...config, headers: new AxiosHeaders() },
      }),
    );
}

/** The first `times` requests are refused, as with a session that was just replaced; the rest work. */
function refuseFirst(times: number) {
  const sent: InternalAxiosRequestConfig[] = [];
  api.defaults.adapter = (config: InternalAxiosRequestConfig) => {
    sent.push(config);
    const response = { status: sent.length <= times ? 401 : 200, data: { ok: true }, statusText: "", headers: {}, config };
    return response.status === 200 ? Promise.resolve(response) : Promise.reject(new AxiosError("fail", "ERR_BAD_REQUEST", config, {}, response));
  };
  return sent;
}

describe("api client", () => {
  it("sends X-Requested-With on every request (the API refuses changing requests without it)", () => {
    expect(api.defaults.headers["X-Requested-With"]).toBe("XMLHttpRequest");
  });

  afterEach(() => resetUnauthorizedHandler());

  it("sends credentials and targets /api", () => {
    expect(api.defaults.withCredentials).toBe(true);
    expect(api.defaults.baseURL).toBe("/api");
  });

  it("calls the unauthorized handler on a 401", async () => {
    const handler = vi.fn(() => Promise.resolve(false));
    setUnauthorizedHandler(handler);
    respondWith(401);

    await expect(api.get("/boards")).rejects.toBeInstanceOf(AxiosError);
    expect(handler).toHaveBeenCalledOnce();
  });

  it("does not treat a 401 from an auth endpoint as an expired session", async () => {
    const handler = vi.fn(() => Promise.resolve(false));
    setUnauthorizedHandler(handler);
    respondWith(401);

    await expect(api.post("/auth/login", {})).rejects.toBeInstanceOf(AxiosError);
    expect(handler).not.toHaveBeenCalled();
  });

  it.each(["/auth/login", "auth/login", "http://localhost:3000/api/auth/me"])(
    "recognises %s as an auth endpoint",
    (url) => expect(isAuthEndpoint(url)).toBe(true),
  );

  it.each(["/boards", "boards/auth", "/authors", "http://localhost:3000/auth/login", undefined])("does not treat %s as an auth endpoint", (url) =>
    expect(isAuthEndpoint(url)).toBe(false),
  );

  it("does not navigate on a 401 before an auth handler is registered", async () => {
    const assign = vi.spyOn(window.location, "assign").mockImplementation(() => {});
    respondWith(401);

    await expect(api.get("/boards")).rejects.toBeInstanceOf(AxiosError);
    expect(assign).not.toHaveBeenCalled();
  });

  it("sends a request again, unchanged, when there is a session after all (#279)", async () => {
    setUnauthorizedHandler(() => Promise.resolve(true));
    const sent = refuseFirst(1);

    await expect(api.post("/boards/1/tickets", { title: "Poster" }, { params: { a: 1 } })).resolves.toMatchObject({ data: { ok: true } });

    expect(sent).toHaveLength(2);
    for (const { method, baseURL, url, params, data, headers } of sent) {
      expect({ method, baseURL, url, params, data }).toEqual({ method: "post", baseURL: "/api", url: "/boards/1/tickets", params: { a: 1 }, data: '{"title":"Poster"}' });
      expect(headers["X-Requested-With"]).toBe("XMLHttpRequest");
      expect(headers["Content-Type"]).toBe("application/json");
    }
  });

  it("sends it again only once, and not when signed out", async () => {
    setUnauthorizedHandler(() => Promise.resolve(true));
    const refused = refuseFirst(5);
    await expect(api.get("/boards")).rejects.toMatchObject({ response: { status: 401 } });
    expect(refused).toHaveLength(2);

    setUnauthorizedHandler(() => Promise.resolve(false));
    const signedOut = refuseFirst(1);
    await expect(api.get("/boards")).rejects.toMatchObject({ response: { status: 401 } });
    expect(signedOut).toHaveLength(1);
  });

  it.each(["put", "delete"] as const)("sends a changed profile again too: %s (#279)", async (method) => {
    setUnauthorizedHandler(() => Promise.resolve(true));
    const sent = refuseFirst(1);
    await expect(api.request({ method, url: "/auth/me/avatar" })).resolves.toMatchObject({ status: 200 });
    expect(sent).toHaveLength(2);
  });

  it("asking who is signed in is never sent again: that is the question itself", async () => {
    const handler = vi.fn(() => Promise.resolve(true));
    setUnauthorizedHandler(handler);
    const sent = refuseFirst(1);
    await expect(api.get("/auth/me")).rejects.toMatchObject({ response: { status: 401 } });
    expect(handler).not.toHaveBeenCalled();
    expect(sent).toHaveLength(1);
  });

  it("asks once for requests that are refused together", async () => {
    const handler = vi.fn(() => new Promise<boolean>((done) => setTimeout(() => done(true), 5)));
    setUnauthorizedHandler(handler);
    const sent = refuseFirst(3);

    await Promise.all([api.get("/boards"), api.get("/me/tasks"), api.get("/notifications")]);

    expect(handler).toHaveBeenCalledOnce();
    expect(sent).toHaveLength(6);
  });

  it("ignores other error statuses", async () => {
    const handler = vi.fn(() => Promise.resolve(false));
    setUnauthorizedHandler(handler);
    respondWith(403);

    await expect(api.get("/boards")).rejects.toBeInstanceOf(AxiosError);
    expect(handler).not.toHaveBeenCalled();
  });
});
