import { beforeEach, describe, expect, it } from "vitest";
import { forgetPageData, keepPageData, lastLoaded, loadPageData } from "@/lib/pageData";

const later = <T>() => {
  let resolve!: (v: T) => void, reject!: (e: unknown) => void;
  const promise = new Promise<T>((res, rej) => ((resolve = res), (reject = rej)));
  return { promise, resolve, reject };
};

/** The last-loaded copies of Home and My tasks (#166). */
describe("pageData", () => {
  beforeEach(() => forgetPageData());

  it("a request still running is shared, and its answer is kept for next time", async () => {
    const answer = later<string>();
    let calls = 0;
    const fetcher = () => (calls++, answer.promise);

    const first = loadPageData("k", fetcher);
    const second = loadPageData("k", fetcher);
    answer.resolve("fresh");

    expect(await first).toBe("fresh");
    expect(await second).toBe("fresh");
    expect(calls).toBe(1);
    expect(lastLoaded("k")).toBe("fresh");
  });

  it("a finished request isn't reused: the next load asks again", async () => {
    let n = 0;
    await loadPageData("k", async () => ++n);
    expect(await loadPageData("k", async () => ++n)).toBe(2);
    expect(lastLoaded("k")).toBe(2);
  });

  it("a failed request keeps the last good copy and doesn't block the next one", async () => {
    await loadPageData("k", async () => "good");
    await expect(loadPageData("k", () => Promise.reject(new Error("down")))).rejects.toThrow("down");
    expect(lastLoaded("k")).toBe("good");
    expect(await loadPageData("k", async () => "again")).toBe("again");
  });

  it("forgetting (another user) drops every copy, also the answer of a request that was still running", async () => {
    const answer = later<string>();
    await loadPageData("a", async () => "previous user's");
    const running = loadPageData("b", () => answer.promise);

    forgetPageData();
    answer.resolve("previous user's too");
    await running;

    expect(lastLoaded("a")).toBeUndefined();
    expect(lastLoaded("b")).toBeUndefined();
  });

  it("a page can put its own changed copy back", () => {
    keepPageData("k", "changed here");
    expect(lastLoaded("k")).toBe("changed here");
  });
});
