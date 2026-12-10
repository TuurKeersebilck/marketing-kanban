import { AxiosError, AxiosHeaders, type InternalAxiosRequestConfig } from "axios";
import { afterEach, describe, expect, it, vi } from "vitest";
import { api, resetUnauthorizedHandler, setUnauthorizedHandler } from "@/services/api";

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

  it("ignores other error statuses", async () => {
    const handler = vi.fn();
    setUnauthorizedHandler(handler);
    respondWith(403);

    await expect(api.get("/boards")).rejects.toBeInstanceOf(AxiosError);
    expect(handler).not.toHaveBeenCalled();
  });
});
