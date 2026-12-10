import { AxiosError, AxiosHeaders, type AxiosResponse } from "axios";
import { beforeEach, describe, expect, it, vi } from "vitest";

const toastMock = { success: vi.fn(), error: vi.fn(), info: vi.fn(), successWithUndo: vi.fn() };
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => toastMock }));

const { useApiCall } = await import("@/composables/useApiCall");

function apiFailure(code: string, message: string) {
  const config = { headers: new AxiosHeaders() };
  const response = { status: 409, data: { code, message }, statusText: "", headers: {}, config } as AxiosResponse;
  return new AxiosError("fail", "ERR_BAD_REQUEST", config, {}, response);
}

describe("useApiCall", () => {
  beforeEach(() => vi.clearAllMocks());

  it("returns the result, passes arguments and toggles loading", async () => {
    let seenLoading = false;
    const { execute, loading } = useApiCall(async (a: number, b: number) => {
      seenLoading = loading.value;
      return a + b;
    });

    expect(await execute(2, 3)).toBe(5);
    expect(seenLoading).toBe(true);
    expect(loading.value).toBe(false);
  });

  it("captures the normalised error and returns undefined instead of throwing", async () => {
    const { execute, error, loading } = useApiCall(() => Promise.reject(apiFailure("PREFIX_TAKEN", "Prefix is taken.")));

    expect(await execute()).toBeUndefined();
    expect(error.value).toMatchObject({ code: "PREFIX_TAKEN", message: "Prefix is taken.", status: 409 });
    expect(loading.value).toBe(false);
    expect(toastMock.error).not.toHaveBeenCalled();
  });

  it("toasts errors and successes only when asked", async () => {
    const failing = useApiCall(() => Promise.reject(apiFailure("X", "Nope.")), { errorToast: true });
    await failing.execute();
    expect(toastMock.error).toHaveBeenCalledWith("Nope.");

    const ok = useApiCall(() => Promise.resolve(1), { successMessage: "Saved" });
    await ok.execute();
    expect(toastMock.success).toHaveBeenCalledWith("Saved");
  });

  it("clears the previous error on a new call", async () => {
    let fail = true;
    const { execute, error } = useApiCall(() => (fail ? Promise.reject(apiFailure("X", "Nope.")) : Promise.resolve(1)));

    await execute();
    fail = false;
    await execute();

    expect(error.value).toBeNull();
  });
});
