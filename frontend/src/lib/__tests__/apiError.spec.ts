import { AxiosError, AxiosHeaders, type AxiosResponse } from "axios";
import { describe, expect, it } from "vitest";
import { NETWORK_ERROR, UNKNOWN_ERROR, toApiError } from "@/lib/apiError";

function axiosErrorWith(status: number, data: unknown) {
  const response = { status, data, statusText: "", headers: {}, config: { headers: new AxiosHeaders() } } as AxiosResponse;
  return new AxiosError("Request failed", "ERR_BAD_REQUEST", response.config, {}, response);
}

describe("toApiError", () => {
  it("uses the backend error shape", () => {
    const err = axiosErrorWith(400, { code: "INVALID_PREFIX", message: "Invalid prefix.", errors: { prefix: ["Too long."] } });

    expect(toApiError(err)).toEqual({
      code: "INVALID_PREFIX",
      message: "Invalid prefix.",
      fieldErrors: { prefix: ["Too long."] },
      status: 400,
    });
  });

  it("defaults fieldErrors to an empty object", () => {
    const err = axiosErrorWith(404, { code: "BOARD_NOT_FOUND", message: "Board not found." });

    expect(toApiError(err).fieldErrors).toEqual({});
  });

  it("reports a network error when no response arrived", () => {
    const err = new AxiosError("Network Error", "ERR_NETWORK", undefined, {});

    expect(toApiError(err).code).toBe(NETWORK_ERROR);
  });

  it("falls back for responses that are not our error shape", () => {
    const err = axiosErrorWith(502, "<html>Bad gateway</html>");

    const result = toApiError(err, "Fallback");
    expect(result).toMatchObject({ code: UNKNOWN_ERROR, message: "Fallback", status: 502 });
  });

  it("falls back for non-Axios errors", () => {
    expect(toApiError(new Error("boom")).code).toBe(UNKNOWN_ERROR);
  });
});
