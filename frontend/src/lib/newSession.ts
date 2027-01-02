/**
 * A new password gives this browser a new session (#279). Until the answer with its cookie is here, the other tabs still
 * send the old one. The tab making the change holds this lock until then; closing the tab lets go of it.
 */
const LOCK = "mk-new-session";

// Not there without HTTPS (and outside a browser): then there is nothing to wait for.
const locks = (): LockManager | undefined => navigator.locks;

/** Runs the request that answers with a new session. */
export function gettingNewSession<T>(request: () => Promise<T>): Promise<T> {
  return locks()?.request(LOCK, request) ?? request();
}

/** Waits while a tab of this browser is getting a new session. Not forever: when that request hangs, pages still open. */
export async function newSessionArrived(): Promise<void> {
  await locks()?.request(LOCK, { mode: "shared", signal: AbortSignal.timeout(5000) }, () => {}).catch(() => {});
}
