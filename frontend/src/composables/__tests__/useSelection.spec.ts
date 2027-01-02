import { describe, expect, it } from "vitest";
import { nextTick, ref } from "vue";
import { MAX_SELECTED, checkedState, useSelection } from "@/composables/useSelection";

const make = (ids: string[]) => {
  const all = ref(ids);
  return { all, ...useSelection(all) };
};
const many = (n: number) => Array.from({ length: n }, (_, i) => `t${i}`);

describe("useSelection (#257)", () => {
  it("ticks and unticks one, in the order of the page", () => {
    const s = make(["a", "b", "c"]);
    s.toggle("c");
    s.toggle("a");
    expect([...s.selected.value]).toEqual(["a", "c"]);
    s.toggle("c");
    expect([...s.selected.value]).toEqual(["a"]);
  });

  it("with Shift: everything from the last one, both ways, and off again", () => {
    const s = make(["a", "b", "c", "d", "e"]);
    s.toggle("b");
    s.toggle("d", true);
    expect([...s.selected.value]).toEqual(["b", "c", "d"]);
    s.toggle("a", true); // from d back to a
    expect([...s.selected.value]).toEqual(["a", "b", "c", "d"]);
    s.toggle("c", true); // c was on, so from a to c goes off
    expect([...s.selected.value]).toEqual(["d"]);
  });

  it("a range without a start, or from one that is gone, is only this one", async () => {
    const s = make(["a", "b", "c"]);
    s.toggle("c", true);
    expect([...s.selected.value]).toEqual(["c"]);
    s.toggle("a");
    s.all.value = ["b", "c"];
    await nextTick();
    s.toggle("b", true);
    expect([...s.selected.value]).toEqual(["b", "c"]);
  });

  it("forgets what is no longer on the page, also when it comes back", async () => {
    const s = make(["a", "b", "c"]);
    s.toggleAll(["a", "b", "c"]);
    s.all.value = ["a"];
    expect([...s.selected.value]).toEqual(["a"]); // at once
    await nextTick();
    s.all.value = ["a", "b", "c"];
    await nextTick();
    expect([...s.selected.value]).toEqual(["a"]);
  });

  it("a whole column on, the rest of it, and off", () => {
    const s = make(["a", "b", "c", "x"]);
    s.toggle("x");
    s.toggle("b");
    expect(checkedState(["a", "b", "c"], s.selected.value)).toBe("indeterminate");
    s.toggleAll(["a", "b", "c"]);
    expect(checkedState(["a", "b", "c"], s.selected.value)).toBe(true);
    s.toggleAll(["a", "b", "c"]);
    expect(checkedState(["a", "b", "c"], s.selected.value)).toBe(false);
    expect([...s.selected.value]).toEqual(["x"]);
  });

  it("holds 100 at most and says when something didn't fit", () => {
    const ids = many(150);
    const s = make(ids);
    expect(s.toggleAll(ids)).toBe(false);
    expect([...s.selected.value]).toEqual(ids.slice(0, MAX_SELECTED));
    expect(s.toggle("t120")).toBe(false);
    expect(s.selected.value.has("t120")).toBe(false);
    expect(s.toggle("t3")).toBe(true); // off always fits
    expect(s.toggle("t120")).toBe(true);
    expect(s.toggleAll(ids)).toBe(true); // full: a second press takes them off
    expect(s.selected.value.size).toBe(0);

    s.toggle("t149");
    expect(s.toggle("t0", true)).toBe(false); // a range that is too long keeps the side it started from
    expect([...s.selected.value]).toEqual(ids.slice(50));
  });
});
