/**
 * What Home and My tasks loaded last (#166), so coming back shows it at once while a fresh copy loads, and
 * so the router can start a page's request before the page's code has arrived. Only in memory: a reload
 * starts empty, and the auth store empties it whenever the signed-in user changes.
 */
type Entry = { value?: unknown; pending?: Promise<unknown>; latest: number };
const entries = new Map<string, Entry>();
let generation = 0;

function entryFor(key: string): Entry {
  let entry = entries.get(key);
  if (!entry) entries.set(key, (entry = { latest: 0 }));
  return entry;
}

/** The last value for `key`, if any. Possibly out of date: always load a fresh one too. */
export function lastLoaded<T>(key: string): T | undefined {
  return entries.get(key)?.value as T | undefined;
}

/**
 * A fresh value. By default it joins a request for `key` that is still running: right for a page that just
 * opened, whose request the router may have started. `fresh` always starts a new one: for a reload because
 * something changed, which a request sent before that change can't include. Only the newest request's answer
 * is kept, and none that started before `forgetPageData`.
 */
export function loadPageData<T>(key: string, fetcher: () => Promise<T>, options: { fresh?: boolean } = {}): Promise<T> {
  const entry = entryFor(key);
  if (entry.pending && !options.fresh) return entry.pending as Promise<T>;
  const started = generation;
  const request = ++entry.latest;
  const pending: Promise<T> = fetcher()
    .then((value) => {
      if (started === generation && request === entry.latest) entry.value = value;
      return value;
    })
    .finally(() => {
      if (entry.pending === pending) entry.pending = undefined;
    });
  entry.pending = pending;
  return pending;
}

/** Replaces the last value, for a page that changed its own copy (a ticket moved on My tasks). */
export function keepPageData(key: string, value: unknown) {
  // The same entry: a request still running must still be able to clear itself from it.
  entryFor(key).value = value;
}

/** Another user, or nobody: nothing of what the previous one saw may show. */
export function forgetPageData() {
  generation++;
  entries.clear();
}

export const PAGE_KEYS = { overview: "boards/overview", myTasks: "me/tasks" } as const;
