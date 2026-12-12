import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises } from "@vue/test-utils";

/** A stand-in hub connection: records handlers and invocations, lets the test fire server messages. */
const hub = vi.hoisted(() => {
  const state = {
    state: "Disconnected",
    handlers: new Map<string, (payload: unknown) => void>(),
    reconnected: undefined as undefined | (() => Promise<void>),
    invoke: vi.fn(async (_method: string, _boardId: string): Promise<unknown> => true),
    start: vi.fn(async () => {
      state.state = "Connected";
    }),
    options: undefined as undefined | { headers?: Record<string, string> },
  };
  return state;
});

vi.mock("@microsoft/signalr", () => {
  class HubConnectionBuilder {
    withUrl(_url: string, options: { headers?: Record<string, string> }) {
      hub.options = options;
      return this;
    }
    withAutomaticReconnect() { return this; }
    configureLogging() { return this; }
    build() {
      return {
        get state() { return hub.state; },
        on: (name: string, handler: (payload: unknown) => void) => hub.handlers.set(name, handler),
        onreconnected: (handler: () => Promise<void>) => (hub.reconnected = handler),
        onclose: () => {},
        start: hub.start,
        invoke: hub.invoke,
        stop: async () => { hub.state = "Disconnected"; },
      };
    }
  }
  return {
    HubConnectionBuilder,
    HubConnectionState: { Connected: "Connected", Disconnected: "Disconnected" },
    LogLevel: { Warning: 3 },
  };
});

import { resetLive, restartLive, watchBoard, watchInbox, type BoardListener } from "@/services/live";
import { isNotOlder } from "@/composables/useLiveBoard";

const listener = (): BoardListener & Record<string, ReturnType<typeof vi.fn>> => ({
  ticketChanged: vi.fn(), ticketDeleted: vi.fn(), boardChanged: vi.fn(), accessLost: vi.fn(), reconnected: vi.fn(),
});

describe("live board connection", () => {
  beforeEach(() => {
    hub.state = "Disconnected";
    hub.handlers.clear();
    hub.invoke.mockReset().mockResolvedValue(true);
    hub.start.mockClear();
  });
  afterEach(() => resetLive());

  it("connects with the CSRF header, joins the board and passes on only its own events", async () => {
    const soc = listener();
    const web = listener();
    watchBoard("soc", soc);
    watchBoard("web", web);
    await flushPromises();

    expect(hub.start).toHaveBeenCalledTimes(1); // one connection for every board
    expect(hub.options?.headers?.["X-Requested-With"]).toBe("XMLHttpRequest");
    expect(hub.invoke).toHaveBeenCalledWith("JoinBoard", "soc");
    expect(hub.invoke).toHaveBeenCalledWith("JoinBoard", "web");

    hub.handlers.get("ticketChanged")!({ id: "t1", boardId: "soc" });
    hub.handlers.get("ticketDeleted")!({ boardId: "web", ticketId: "t2", deletedBy: "u1" });
    hub.handlers.get("boardChanged")!({ boardId: "soc" });

    expect(soc.ticketChanged).toHaveBeenCalledWith({ id: "t1", boardId: "soc" });
    expect(web.ticketChanged).not.toHaveBeenCalled();
    expect(web.ticketDeleted).toHaveBeenCalledWith("t2", "u1");
    expect(soc.boardChanged).toHaveBeenCalledTimes(1);
    expect(web.boardChanged).not.toHaveBeenCalled();
  });

  it("reports a refused join and lost access", async () => {
    hub.invoke.mockResolvedValue(false);
    const soc = listener();
    watchBoard("soc", soc);
    await flushPromises();
    expect(soc.accessLost).toHaveBeenCalledTimes(1);

    hub.handlers.get("boardAccessLost")!({ boardId: "soc" });
    expect(soc.accessLost).toHaveBeenCalledTimes(2);
  });

  it("leaves when the last listener stops, and stops passing events on", async () => {
    const soc = listener();
    const stop = watchBoard("soc", soc);
    await flushPromises();

    stop();
    expect(hub.invoke).toHaveBeenCalledWith("LeaveBoard", "soc");
    hub.handlers.get("ticketChanged")!({ id: "t1", boardId: "soc" });
    expect(soc.ticketChanged).not.toHaveBeenCalled();
  });

  it("joins again after a reconnect and asks the board to reload", async () => {
    const soc = listener();
    watchBoard("soc", soc);
    await flushPromises();
    hub.invoke.mockClear();

    await hub.reconnected!();

    expect(hub.invoke).toHaveBeenCalledWith("JoinBoard", "soc");
    expect(soc.reconnected).toHaveBeenCalledTimes(1);
  });

  it("opens a new connection for a new user and joins again under it", async () => {
    const soc = listener();
    watchBoard("soc", soc);
    await flushPromises();
    hub.invoke.mockClear();

    await restartLive();
    await flushPromises();

    expect(hub.start).toHaveBeenCalledTimes(2);
    expect(hub.invoke).toHaveBeenCalledWith("JoinBoard", "soc");
    expect(soc.reconnected).toHaveBeenCalledTimes(1);
  });
});

describe("live board connection when the hub is down at first", () => {
  beforeEach(() => {
    hub.state = "Disconnected";
    hub.handlers.clear();
    hub.invoke.mockReset().mockResolvedValue(true);
    hub.start.mockReset();
  });
  afterEach(async () => {
    hub.start.mockReset().mockImplementation(async () => { hub.state = "Connected"; });
    await resetLive();
  });

  it("tells boards that waited to reload once any start succeeds", async () => {
    hub.start.mockRejectedValueOnce(new Error("down")).mockImplementation(async () => { hub.state = "Connected"; });
    const first = listener();
    watchBoard("soc", first);
    await flushPromises(); // the first start failed, a retry is scheduled

    watchBoard("soc", listener()); // a second view starts it again right away
    await flushPromises();

    expect(hub.invoke).toHaveBeenCalledWith("JoinBoard", "soc");
    expect(first.reconnected).toHaveBeenCalledTimes(1); // it may have missed events while waiting
  });
});

describe("isNotOlder", () => {
  it("never puts an older card over a newer one", () => {
    const newer = { updatedAt: "2026-12-11T10:00:00Z" };
    const older = { updatedAt: "2026-12-11T09:00:00Z" };
    expect(isNotOlder(older, newer)).toBe(false);
    expect(isNotOlder(newer, older)).toBe(true);
    expect(isNotOlder(newer, newer)).toBe(true); // a reorder in a column keeps updatedAt
    expect(isNotOlder(newer, undefined)).toBe(true);
  });

  it("the bell alone opens the connection, hears inboxChanged, and reads again after a reconnect (#95)", async () => {
    const changed = vi.fn();
    const stop = watchInbox(changed);
    await flushPromises();
    expect(hub.start).toHaveBeenCalledTimes(1);
    expect(hub.invoke).not.toHaveBeenCalled(); // no board to join

    hub.handlers.get("inboxChanged")!(undefined);
    expect(changed).toHaveBeenCalledTimes(1);

    await hub.reconnected!();
    expect(changed).toHaveBeenCalledTimes(2); // may have missed one meanwhile

    stop();
    hub.handlers.get("inboxChanged")!(undefined);
    expect(changed).toHaveBeenCalledTimes(2);
  });
});
