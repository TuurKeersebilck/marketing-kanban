/**
 * What Home and My tasks loaded last (#166), so coming back shows it at once while a fresh copy loads, and
 * so the router can start a page's request before the page's code has arrived. Only in memory: a reload
 * starts empty, and the auth store empties it whenever the signed-in user changes.
 */
type Entry = { value?: unknown; pending?: Promise<unknown> };
const entries = new Map<string, Entry>();
let generation = 0;

/** The last value for `key`, if any. Possibly out of date: always load a fresh one too. */
export function lastLoaded<T>(key: string): T | undefined {
  return entries.get(key)?.value as T | undefined;
}

/**
 * A fresh value: joins a request for `key` that is still running (it started no earlier than now would),
 * otherwise starts one. A request that started before `forgetPageData` never fills the store.
 */
export function loadPageData<T>(key: string, fetcher: () => Promise<T>): Promise<T> {
  const entry = entries.get(key) ?? {};
  entries.set(key, entry);
  if (entry.pending) return entry.pending as Promise<T>;
  const started = generation;
  const pending = fetcher().then(
    (value) => {
      if (started === generation) entry.value = value;
      return value;
    },
  ).finally(() => {
    if (entry.pending === pending) entry.pending = undefined;
  });
  entry.pending = pending;
  return pending;
}

/** Replaces the last value, for a page that changed its own copy (a ticket moved on My tasks). */
export function keepPageData(key: string, value: unknown) {
  entries.set(key, { ...entries.get(key), value });
}

/** Another user, or nobody: nothing of what the previous one saw may show. */
export function forgetPageData() {
  generation++;
  entries.clear();
}

export const PAGE_KEYS = { overview: "boards/overview", myTasks: "me/tasks" } as const;
