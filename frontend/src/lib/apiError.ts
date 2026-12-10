import { isAxiosError } from "axios";

/** The error body every backend endpoint returns (backend ErrorResponse). */
export interface ApiErrorBody {
  code: string;
  message: string;
  errors?: Record<string, string[]>;
}

export interface ApiError {
  /** Stable SCREAMING_SNAKE_CASE code from the backend, or a client-side one below. */
  code: string;
  /** Human-readable message, safe to show in a toast. */
  message: string;
  /** Field name → messages, for showing next to form inputs. Empty when there are none. */
  fieldErrors: Record<string, string[]>;
  /** HTTP status, or undefined when no response arrived. */
  status?: number;
}

export const NETWORK_ERROR = "NETWORK_ERROR";
export const UNKNOWN_ERROR = "UNKNOWN_ERROR";

function isApiErrorBody(data: unknown): data is ApiErrorBody {
  return (
    typeof data === "object" &&
    data !== null &&
    typeof (data as ApiErrorBody).code === "string" &&
    typeof (data as ApiErrorBody).message === "string"
  );
}

/** Normalises anything thrown by an API call into an {@link ApiError}. */
export function toApiError(err: unknown, fallback = "Something went wrong. Please try again."): ApiError {
  if (isAxiosError(err)) {
    const data: unknown = err.response?.data;
    if (err.response && isApiErrorBody(data)) {
      return {
        code: data.code,
        message: data.message,
        fieldErrors: data.errors ?? {},
        status: err.response.status,
      };
    }
    if (!err.response) {
      return {
        code: NETWORK_ERROR,
        message: "Can't reach the server. Check your connection and try again.",
        fieldErrors: {},
      };
    }
    return { code: UNKNOWN_ERROR, message: fallback, fieldErrors: {}, status: err.response.status };
  }
  return { code: UNKNOWN_ERROR, message: fallback, fieldErrors: {} };
}
