import { beforeEach, describe, expect, it, vi, type MockInstance } from "vitest";
import { flushPromises } from "@vue/test-utils";
import { createMemoryHistory, createRouter } from "vue-router";
import { installLoadErrorHandler } from "@/router/loadErrors";
import { browser } from "@/lib/browser";

const toast = vi.hoisted(() => ({ error: vi.fn() }));
vi.mock("vue-sonner", () => ({ toast }));

const page = { template: "<p />" };

/** What Vite's own import wrapper does when a file of a page is gone: tell the window, then fail. */
function gone(): Promise<never> {
  const error = new TypeError("Failed to fetch dynamically imported module: /assets/Old-abc123.js");
  window.dispatchEvent(Object.assign(new Event("vite:preloadError", { cancelable: true }), { payload: error }));
  return Promise.reject(error);
}

function makeRouter(other: () => Promise<unknown> = gone) {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: "/", component: page },
      { path: "/other", component: other as () => Promise<typeof page> },
    ],
  });
  installLoadErrorHandler(router);
  return router;
}

describe("a page whose file is gone (#218)", () => {
  const fetch = vi.fn();
  let assign: MockInstance<typeof browser.assign>;
  let reload: MockInstance<typeof browser.reload>;

  beforeEach(() => {
    vi.clearAllMocks();
    assign = vi.spyOn(browser, "assign").mockImplementation(() => {});
    reload = vi.spyOn(browser, "reload").mockImplementation(() => {});
    vi.stubGlobal("fetch", fetch);
    fetch.mockResolvedValue({ ok: true });
  });

  it("loads the address the person wanted, once", async () => {
    const router = makeRouter();
    await router.push("/");
    await router.push("/other?label=1#x").catch(() => {});
    await flushPromises();

    expect(assign.mock.calls).toEqual([["/other?label=1#x"]]);
    expect(toast.error).not.toHaveBeenCalled();
  });

  it("does not load again on its own when the tab was only just loaded: that could go on forever", async () => {
    await makeRouter().push("/other").catch(() => {});
    await flushPromises();

    expect(assign).not.toHaveBeenCalled();
    expect(reload).not.toHaveBeenCalled();
    toast.error.mock.calls[0]![1].action.onClick();
    expect(reload).toHaveBeenCalledOnce();
  });

  it.each([
    ["no connection", () => fetch.mockRejectedValue(new TypeError("Failed to fetch"))],
    ["a server that is restarting", () => fetch.mockResolvedValue({ ok: false })],
  ])("stays on the page with %s, and offers to try again", async (_, setUp) => {
    setUp();
    const router = makeRouter();
    await router.push("/");
    await router.push("/other").catch(() => {});
    await flushPromises();

    expect(assign).not.toHaveBeenCalled();
    expect(router.currentRoute.value.path).toBe("/");
    toast.error.mock.calls[0]![1].action.onClick();
    expect(assign).toHaveBeenCalledWith("/other");
  });

  it("leaves other errors alone, and still logs them", async () => {
    const log = vi.spyOn(console, "error").mockImplementation(() => {});
    const bug = new Error("a bug in a page");
    const router = makeRouter(() => Promise.reject(bug));
    await router.push("/");
    await router.push("/other").catch(() => {});
    await flushPromises();

    expect(assign).not.toHaveBeenCalled();
    expect(toast.error).not.toHaveBeenCalled();
    expect(log).toHaveBeenCalledWith(bug);
    log.mockRestore();
  });
});
