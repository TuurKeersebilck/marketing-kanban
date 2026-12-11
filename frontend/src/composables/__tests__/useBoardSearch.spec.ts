import { describe, expect, it, vi, beforeEach } from "vitest";
import { flushPromises } from "@vue/test-utils";
import { nextTick, ref } from "vue";
import { useBoardSearch } from "@/composables/useBoardSearch";
import { searchService } from "@/services/search";

vi.mock("@/services/search", async (orig) => ({
  ...(await orig<typeof import("@/services/search")>()),
  searchService: { search: vi.fn(), boardTicketIds: vi.fn() },
}));

/** An answer the test releases when it wants. */
function later<T>() {
  let release!: (value: T) => void;
  const promise = new Promise<T>((r) => (release = r));
  return { promise, release };
}

describe("useBoardSearch", () => {
  beforeEach(() => vi.resetAllMocks());

  it("asks again when the tickets change, keeping the old answer until the new one comes", async () => {
    const second = later<string[]>();
    vi.mocked(searchService.boardTicketIds).mockResolvedValueOnce(["a"]).mockReturnValueOnce(second.promise);
    const revision = ref("t1:1");
    const ids = useBoardSearch(ref("b1"), ref("invoice"), revision);
    await flushPromises();
    expect([...ids.value!]).toEqual(["a"]);

    revision.value = "t1:2"; // a description was edited
    await nextTick();
    expect(searchService.boardTicketIds).toHaveBeenCalledTimes(2);
    expect([...ids.value!]).toEqual(["a"]); // no flicker meanwhile
    second.release(["a", "b"]);
    await flushPromises();
    expect([...ids.value!]).toEqual(["a", "b"]);
  });

  it("forgets the answer when the text changes and doesn't ask without text", async () => {
    const second = later<string[]>();
    vi.mocked(searchService.boardTicketIds).mockResolvedValueOnce(["a"]).mockReturnValueOnce(second.promise);
    const q = ref("invoice");
    const ids = useBoardSearch(ref("b1"), q, ref("r"));
    await flushPromises();
    q.value = "other";
    await nextTick();
    expect(ids.value).toBeNull();
    q.value = "";
    await nextTick();
    second.release(["late"]); // the answer for "other" comes after the text was cleared
    await flushPromises();
    expect(ids.value).toBeNull();
    expect(searchService.boardTicketIds).toHaveBeenCalledTimes(2);
  });
});
