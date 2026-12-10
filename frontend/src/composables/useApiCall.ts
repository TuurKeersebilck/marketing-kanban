import { ref, type Ref } from "vue";
import { toApiError, type ApiError } from "@/lib/apiError";
import { useAppToast } from "./useAppToast";

interface ApiCallOptions {
  /** Show a success toast with this message when the call succeeds. */
  successMessage?: string;
  /** Show the error as a toast when the call fails. Off for forms that show errors inline. */
  errorToast?: boolean;
}

/**
 * Wraps an API call with loading state and normalised errors.
 * `execute` never throws: it returns the result, or undefined when the call failed.
 * Use `loading` to disable submit buttons so a form can't be sent twice.
 *
 * @example
 * const { execute: save, loading: saving, error } = useApiCall(
 *   (input: BoardInput) => boardService.create(input),
 *   { successMessage: "Board created", errorToast: true },
 * );
 */
export function useApiCall<TArgs extends unknown[], TResult>(
  fn: (...args: TArgs) => Promise<TResult>,
  options: ApiCallOptions = {},
) {
  const loading = ref(false);
  const error: Ref<ApiError | null> = ref(null);
  const toast = useAppToast();

  const execute = async (...args: TArgs): Promise<TResult | undefined> => {
    loading.value = true;
    error.value = null;
    try {
      const result = await fn(...args);
      if (options.successMessage) toast.success(options.successMessage);
      return result;
    } catch (err: unknown) {
      const apiError = toApiError(err);
      error.value = apiError;
      if (options.errorToast) toast.error(apiError.message);
      if (import.meta.env.DEV) console.error("[api]", err);
      return undefined;
    } finally {
      loading.value = false;
    }
  };

  return { execute, loading, error };
}
