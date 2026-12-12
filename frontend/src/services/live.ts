import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from "@microsoft/signalr";
import type { Ticket } from "./tickets";

/**
 * Live board updates (#35): one hub connection for the whole app, started when a board first asks
 * for it. It retries for as long as the page is open; after it reconnects every board it showed joins
 * again and is told to reload (events sent meanwhile were missed).
 */
export interface BoardListener {
  ticketChanged(card: Ticket): void;
  /** `deletedBy`: the user who deleted it. */
  ticketDeleted(ticketId: string, deletedBy: string): void;
  /** Columns, labels, members or many positions changed: load the board again. */
  boardChanged(): void;
  /** The caller may no longer see this board. */
  accessLost(): void;
  /** Back after a break: load again, events may have been missed. */
  reconnected(): void;
}

export const HUB_PATH = "/api/hubs/boards";

const listeners = new Map<string, Set<BoardListener>>();
/** The bell (#95): told to read the inbox again when it changed, or after a break (it may have). */
const inboxListeners = new Set<() => void>();
const wanted = () => listeners.size > 0 || inboxListeners.size > 0;
const inboxChanged = () => inboxListeners.forEach((l) => l());
let connection: HubConnection | null = null;
let starting: Promise<void> | null = null;
let retryTimer: ReturnType<typeof setTimeout> | undefined;
/** The connection failed or dropped since it last worked: the next successful start must tell boards to reload. */
let lost = false;

/** 0, 2, 5, 10 s, then every 30 s: never gives up while the page is open. */
const RETRY = [0, 2_000, 5_000, 10_000];
const nextDelay = (attempt: number) => RETRY[attempt] ?? 30_000;

function each(boardId: string, call: (l: BoardListener) => void) {
  for (const l of listeners.get(boardId) ?? []) call(l);
}

function build(): HubConnection {
  const c = new HubConnectionBuilder()
    // The negotiate POST goes through the API's CSRF check like every other change request.
    .withUrl(HUB_PATH, { headers: { "X-Requested-With": "XMLHttpRequest" }, withCredentials: true })
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (ctx) => nextDelay(ctx.previousRetryCount) })
    .configureLogging(LogLevel.Warning)
    .build();
  c.on("ticketChanged", (card: Ticket) => each(card.boardId, (l) => l.ticketChanged(card)));
  c.on("ticketDeleted", (e: { boardId: string; ticketId: string; deletedBy: string }) =>
    each(e.boardId, (l) => l.ticketDeleted(e.ticketId, e.deletedBy)));
  c.on("boardChanged", (e: { boardId: string }) => each(e.boardId, (l) => l.boardChanged()));
  c.on("boardAccessLost", (e: { boardId: string }) => each(e.boardId, (l) => l.accessLost()));
  c.on("inboxChanged", inboxChanged);
  c.onreconnected(async () => {
    inboxChanged();
    for (const boardId of listeners.keys()) {
      await join(boardId);
      each(boardId, (l) => l.reconnected());
    }
  });
  // Automatic reconnect gave up: start over later (not for a connection replaced on purpose).
  c.onclose(() => {
    if (connection !== c) return;
    lost = true;
    scheduleStart(1);
  });
  return c;
}

async function join(boardId: string) {
  if (connection?.state !== HubConnectionState.Connected) return;
  try {
    const allowed = await connection.invoke<boolean>("JoinBoard", boardId);
    if (!allowed) each(boardId, (l) => l.accessLost());
  } catch {
    // The connection dropped meanwhile: onreconnected joins again.
  }
}

function scheduleStart(attempt: number) {
  clearTimeout(retryTimer);
  if (!wanted()) return;
  retryTimer = setTimeout(() => void start(attempt), nextDelay(attempt));
}

async function start(attempt = 0): Promise<void> {
  connection ??= build();
  if (connection.state === HubConnectionState.Connected) return;
  if (connection.state !== HubConnectionState.Disconnected) return starting ?? undefined;
  starting = connection
    .start()
    .then(async () => {
      const missed = lost;
      lost = false;
      if (missed) inboxChanged();
      for (const boardId of listeners.keys()) {
        await join(boardId);
        if (missed) each(boardId, (l) => l.reconnected());
      }
    })
    .catch(() => {
      lost = true;
      scheduleStart(attempt + 1);
    })
    .finally(() => (starting = null));
  return starting;
}

/** Follow one board live. Returns the function that stops it. */
export function watchBoard(boardId: string, listener: BoardListener): () => void {
  const set = listeners.get(boardId) ?? new Set<BoardListener>();
  const first = set.size === 0;
  set.add(listener);
  listeners.set(boardId, set);
  if (connection?.state === HubConnectionState.Connected) {
    if (first) void join(boardId);
  } else {
    void start(); // joins every watched board once connected
  }
  return () => {
    const current = listeners.get(boardId);
    if (!current) return;
    current.delete(listener);
    if (current.size) return;
    listeners.delete(boardId);
    if (connection?.state === HubConnectionState.Connected) void connection.invoke("LeaveBoard", boardId).catch(() => {});
  };
}

/** Hear when the signed-in user's bell changed (#95). Returns the function that stops it. */
export function watchInbox(changed: () => void): () => void {
  inboxListeners.add(changed);
  if (connection?.state !== HubConnectionState.Connected) void start();
  return () => inboxListeners.delete(changed);
}

/**
 * Someone else signed in: a connection keeps the identity it was opened with, so open a new one
 * (boards still followed join again under the new user).
 */
export async function restartLive() {
  const c = connection;
  connection = null;
  await c?.stop();
  lost = true; // events for the new user from before this connection weren't received
  if (wanted()) await start(1);
}

/** For tests: forget the connection. */
export async function resetLive() {
  clearTimeout(retryTimer);
  listeners.clear();
  inboxListeners.clear();
  lost = false;
  const c = connection;
  connection = null;
  await c?.stop();
}
