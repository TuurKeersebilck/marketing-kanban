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

/** Default: send the user to the login page and come back afterwards. */
const redirectToLogin: UnauthorizedHandler = () => {
  const here = window.location.pathname + window.location.search;
  if (here.startsWith("/login")) return;
  window.location.assign(here === "/" ? "/login" : `/login?redirect=${encodeURIComponent(here)}`);
};

let onUnauthorized: UnauthorizedHandler = redirectToLogin;

/** Lets the auth layer replace the 401 behaviour (e.g. clear the session store first). */
export function setUnauthorizedHandler(handler: UnauthorizedHandler) {
  onUnauthorized = handler;
}

/** Restores the default 401 behaviour. For tests. */
export function resetUnauthorizedHandler() {
  onUnauthorized = redirectToLogin;
}

// The single global 401 handler. Auth endpoints are skipped: a failed login is a normal error
// the login form shows, not an expired session.
api.interceptors.response.use(
  (response) => response,
  (error: AxiosError) => {
    const url = error.config?.url ?? "";
    if (error.response?.status === 401 && !url.startsWith("/auth/")) onUnauthorized();
    return Promise.reject(error);
  },
);
