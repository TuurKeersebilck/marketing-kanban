import axios, { type AxiosError } from "axios";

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

type UnauthorizedHandler = () => void;

/**
 * Does nothing until the auth layer (#7) installs its handler (clear the session, go to the login
 * page). Redirecting before a login page exists would only land on "Not found".
 */
const noop: UnauthorizedHandler = () => {};

let onUnauthorized: UnauthorizedHandler = noop;

/** The auth layer registers what a 401 means (clear the session store, redirect to login). */
export function setUnauthorizedHandler(handler: UnauthorizedHandler) {
  onUnauthorized = handler;
}

/** Restores the default 401 behaviour. For tests. */
export function resetUnauthorizedHandler() {
  onUnauthorized = noop;
}

/**
 * True for calls to /api/auth/*. Mirrors how Axios builds the URL: a relative URL is appended to
 * the "/api" baseURL whether or not it starts with "/" ("/auth/login" and "auth/login" both become
 * "/api/auth/login"); an absolute URL is used as is.
 */
export function isAuthEndpoint(url: string | undefined): boolean {
  if (!url) return false;
  const path = /^[a-z][a-z\d+.-]*:\/\//i.test(url) ? new URL(url).pathname : `/api/${url.replace(/^\/+/, "")}`;
  return path.startsWith("/api/auth/");
}

// The single global 401 handler. Auth endpoints are skipped: a failed login is a normal error
// the login form shows, not an expired session.
api.interceptors.response.use(
  (response) => response,
  (error: AxiosError) => {
    if (error.response?.status === 401 && !isAuthEndpoint(error.config?.url)) onUnauthorized();
    return Promise.reject(error);
  },
);
