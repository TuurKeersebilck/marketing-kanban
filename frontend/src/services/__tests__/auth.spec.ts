import { afterEach, describe, expect, it, vi } from "vitest";
import type { InternalAxiosRequestConfig } from "axios";
import { api } from "@/services/api";
import { authService } from "@/services/auth";

/** Like the browser's: one exclusive holder, and everyone who comes later waits for it. */
function fakeLocks() {
  let last: Promise<unknown> = Promise.resolve();
  return {
    request: (_name: string, ...rest: unknown[]) => {
      const run = rest.at(-1) as () => unknown;
      const turn = last.then(run);
      last = turn.catch(() => {});
      return turn;
    },
  };
}

describe("a new session with a new password (#279)", () => {
  afterEach(() => vi.unstubAllGlobals());

  function server() {
    const log: string[] = [];
    let answerChange = () => {};
    api.defaults.adapter = async (config: InternalAxiosRequestConfig) => {
      log.push(`asked ${config.url}`);
      if (config.url === "/auth/change-password") await new Promise<void>((done) => (answerChange = done));
      log.push(`answered ${config.url}`);
      return { status: 200, data: {}, statusText: "", headers: {}, config };
    };
    return { log, answerChange: () => answerChange() };
  }

  it("who is signed in is only asked once the new session has arrived", async () => {
    vi.stubGlobal("navigator", { locks: fakeLocks() });
    const { log, answerChange } = server();

    const changing = authService.changePassword("old", "new");
    const me = authService.me();
    await vi.waitFor(() => expect(log).toEqual(["asked /auth/change-password"]));
    answerChange();
    await Promise.all([changing, me]);

    expect(log).toEqual(["asked /auth/change-password", "answered /auth/change-password", "asked /auth/me", "answered /auth/me"]);
  });

  it("doesn't wait forever for a change that hangs", async () => {
    // Like the browser: the lock isn't free, and the waiting is given up when its signal says so.
    const request = vi.fn((_name: string, options: LockOptions) =>
      new Promise((_, reject) => options.signal!.addEventListener("abort", () => reject(options.signal!.reason as Error))));
    vi.stubGlobal("navigator", { locks: { request } });
    const giveUp = new AbortController();
    const timeout = vi.spyOn(AbortSignal, "timeout").mockReturnValue(giveUp.signal);
    const { log } = server();

    const me = authService.me();
    await vi.waitFor(() => expect(request).toHaveBeenCalledOnce());
    expect(log).toEqual([]);
    giveUp.abort();
    await me;

    expect(log).toEqual(["asked /auth/me", "answered /auth/me"]);
    expect(timeout).toHaveBeenCalledWith(5000);
    timeout.mockRestore();
  });

  it("works without the browser's locks", async () => {
    vi.stubGlobal("navigator", {});
    const { log, answerChange } = server();
    const changing = authService.changePassword("old", "new");
    await authService.me();
    answerChange();
    await changing;
    expect(log).toContain("answered /auth/change-password");
  });
});
