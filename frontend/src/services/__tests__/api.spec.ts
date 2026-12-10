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
    const handler = vi.fn();
    setUnauthorizedHandler(handler);
    respondWith(401);

    await expect(api.get("/boards")).rejects.toBeInstanceOf(AxiosError);
    expect(handler).toHaveBeenCalledOnce();
  });

  it("does not treat a 401 from an auth endpoint as an expired session", async () => {
    const handler = vi.fn();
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

  it("ignores other error statuses", async () => {
    const handler = vi.fn();
    setUnauthorizedHandler(handler);
    respondWith(403);

    await expect(api.get("/boards")).rejects.toBeInstanceOf(AxiosError);
    expect(handler).not.toHaveBeenCalled();
  });
});
