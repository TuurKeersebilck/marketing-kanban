import { describe, expect, it, vi } from "vitest";
import { mount } from "@vue/test-utils";
import DayInput from "@/components/tickets/DayInput.vue";

/** As a parent that takes every day over at once, like the ticket panel. */
function mountIt(value: string | null) {
  const w = mount(DayInput, {
    props: { id: "due", value, onSave: (day: string | null) => void w.setProps({ value: day }) },
    attachTo: document.body,
  });
  const el = w.get("input").element;
  /** What the browser reports after one key: `part` when the field holds only some of a date. */
  const key = async (day: string, part = false) => {
    await w.get("input").trigger("keydown");
    Object.defineProperty(el, "validity", { value: { badInput: part }, configurable: true });
    el.value = day;
    await w.get("input").trigger("input");
    await w.get("input").trigger("change");
  };
  return { w, el, key, saves: () => w.emitted("save") ?? [] };
}

describe("DayInput", () => {
  it("doesn't clear the day when its first digit is typed, and keeps its hands off while typing", async () => {
    const { w, el, key, saves } = mountIt("2027-03-20");
    await key("", true); // 0
    expect(saves()).toEqual([]);
    expect(el.value).toBe(""); // not put back under the hands of who is typing
    await key("2027-01-20"); // 01
    await w.setProps({ value: "2027-05-05" }); // someone else's, meanwhile
    expect(el.value).toBe("2027-01-20");
    await key("2027-01-15");
    expect(saves().at(-1)).toEqual(["2027-01-15", false]); // typed: the panel waits for a pause
    await w.get("input").trigger("blur");
    expect(w.emitted("leave")).toHaveLength(1);
    expect(w.find("[role=alert]").exists()).toBe(false);
    w.unmount();
  });

  it("goes back to the day it had while the year is half typed", async () => {
    const { w, key, saves } = mountIt("2027-03-20");
    for (const day of ["2027-01-20", "0002-01-20", "0020-01-20", "0202-01-20", "2028-01-20"]) await key(day);
    expect(saves().map(([day]) => day)).toEqual(["2027-01-20", "2027-03-20", "2028-01-20"]);
    w.unmount();
  });

  it("keeps a day that was already saved in a pause, when the year is changed after it", async () => {
    vi.useFakeTimers();
    const { w, key, saves } = mountIt("2027-03-20");
    await key("2027-01-15");
    vi.advanceTimersByTime(1500);
    await key("0002-01-15");
    expect(saves()).toEqual([["2027-01-15", false]]);
    // Also when it goes on with another day first.
    await key("2027-01-15");
    vi.advanceTimersByTime(1500);
    await key("2027-01-02");
    await key("0003-01-02");
    expect(saves().at(-1)).toEqual(["2027-01-15", false]);
    vi.useRealTimers();
    w.unmount();
  });

  it("says so when it is left half typed, and takes nothing over", async () => {
    const { w, el, key, saves } = mountIt(null);
    await w.get("input").trigger("keydown");
    Object.defineProperty(el, "validity", { value: { badInput: true }, configurable: true }); // a month in an empty field: no change event
    await w.get("input").trigger("blur");
    expect(w.get("[role=alert]").text()).toContain("whole date");
    expect(el.getAttribute("aria-describedby")).toBe("due-error");
    expect(saves()).toEqual([]);
    await key("2027-01-15");
    expect(w.find("[role=alert]").exists()).toBe(false);
    w.unmount();
  });

  it("clears the day when every part is emptied by keyboard, but not when someone just tabs through", async () => {
    const { w, el, key, saves } = mountIt("2027-03-20");
    await w.get("input").trigger("keydown");
    await w.get("input").trigger("blur");
    expect(saves()).toEqual([]);
    await key("", true); // the first part: the only one the browser reports
    Object.defineProperty(el, "validity", { value: { badInput: false }, configurable: true });
    await w.get("input").trigger("blur");
    expect(saves()).toEqual([[null, true]]);
    expect(el.value).toBe("");
    w.unmount();
  });

  it("doesn't clear a day someone else set while an empty field had the focus", async () => {
    const { w, el, saves } = mountIt(null);
    await w.get("input").trigger("keydown"); // Tab
    await w.setProps({ value: "2027-05-05" });
    await w.get("input").trigger("blur");
    expect(saves()).toEqual([]);
    expect(el.value).toBe("2027-05-05");
    w.unmount();
  });

  it("hands over a picked day, and an emptied field, right away", async () => {
    const { w, el, saves } = mountIt("2027-03-20");
    await w.get("input").trigger("pointerdown");
    for (const day of ["2027-04-01", ""]) {
      el.value = day;
      await w.get("input").trigger("change");
    }
    expect(saves()).toEqual([["2027-04-01", true], [null, true]]);
    w.unmount();
  });

  it("shows someone else's change when nobody is typing", async () => {
    const { w, el } = mountIt("2027-03-20");
    await w.setProps({ value: "2027-05-05" });
    expect(el.value).toBe("2027-05-05");
    w.unmount();
  });
});
