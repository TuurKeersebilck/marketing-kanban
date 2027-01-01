import axios, { type AxiosError, type InternalAxiosRequestConfig } from "axios";

/**
 * The one Axios instance. Views and stores never call Axios directly: they call a service in
 * src/services/ that uses this. The auth cookie is HttpOnly, so `withCredentials` is all auth needs.
 */
export const api = axios.create({
  baseURL: "/api",
  withCredentials: true,
  headers: {
    "Content-Type": "application/json",
    "X-Requested-With": "XMLHttpRequest",
  },
});

/** Answers whether there is a session after all: then the request is sent again. */
type UnauthorizedHandler = () => Promise<boolean>;

/**
 * Does nothing until the auth layer (#7) installs its handler (clear the session, go to the login
 * page). Redirecting before a login page exists would only land on "Not found".
 */
const noop: UnauthorizedHandler = () => Promise.resolve(false);

let onUnauthorized: UnauthorizedHandler = noop;

/** The auth layer registers what a 401 means (a new session by now, or clear the session store and redirect to login). */
export function setUnauthorizedHandler(handler: UnauthorizedHandler) {
  onUnauthorized = handler;
}

/** Restores the default 401 behaviour. For tests. */
export function resetUnauthorizedHandler() {
  onUnauthorized = noop;
}

/**
 * True for calls to /api/auth/*, where a 401 is an ordinary answer: a wrong password, or nobody signed in. Not for
 * changing your profile there, which needs a session like everything else. Mirrors how Axios builds the URL: a
 * relative URL is appended to the "/api" baseURL whether or not it starts with "/" ("/auth/login" and "auth/login"
 * both become "/api/auth/login"); an absolute URL is used as is.
 */
export function isAuthEndpoint(url: string | undefined, method = "get"): boolean {
  if (!url) return false;
  const path = /^[a-z][a-z\d+.-]*:\/\//i.test(url) ? new URL(url).pathname : `/api/${url.replace(/^\/+/, "")}`;
  return path.startsWith("/api/auth/") && !(path.startsWith("/api/auth/me") && method !== "get");
}

let asking: Promise<boolean> | null = null;
/** A page's requests are refused together: they share one answer. */
const hasSessionAfterAll = () => (asking ??= onUnauthorized().finally(() => (asking = null)));

// The single global 401 handler. Auth endpoints are skipped: a failed login is a normal error
// the login form shows, not an expired session. Sending it again is safe, also for a change: a 401 did nothing.
api.interceptors.response.use(
  (response) => response,
  async (error: AxiosError) => {
    const request = error.config as (InternalAxiosRequestConfig & { sentAgain?: boolean }) | undefined;
    if (error.response?.status === 401 && request && !isAuthEndpoint(request.url, request.method) && (await hasSessionAfterAll()) && !request.sentAgain) {
      request.sentAgain = true;
      return api(request);
    }
    return Promise.reject(error);
  },
);
