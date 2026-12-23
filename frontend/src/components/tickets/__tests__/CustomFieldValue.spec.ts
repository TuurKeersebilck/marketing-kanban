import { describe, expect, it } from "vitest";
import { mount } from "@vue/test-utils";
import CustomFieldValue from "@/components/tickets/CustomFieldValue.vue";
import type { BoardField, CustomFieldType } from "@/services/boards";

const field = (type: CustomFieldType): BoardField => ({
  key: "f1", isHidden: false, name: "Budget", type, options: type === "Dropdown" ? [{ id: "o1", name: "Mail" }, { id: "o2", name: "Web" }] : null,
});
const mountIt = (type: CustomFieldType, value: string | null = null, editable = true) =>
  mount(CustomFieldValue, { props: { field: field(type), value, editable, id: "field-f1" }, attachTo: document.body });
const saved = (w: ReturnType<typeof mountIt>) => w.emitted("save")?.map(([value]) => value) ?? [];

describe("CustomFieldValue (#197)", () => {
  it("saves a text as one trimmed line on leaving, and nothing when nothing changed", async () => {
    const w = mountIt("Text", "Winter");
    const text = w.get("textarea");
    await text.trigger("focus");
    await text.trigger("blur");
    expect(saved(w)).toEqual([]);

    await text.trigger("focus");
    await text.setValue("  Winter\nsale ");
    await text.trigger("blur");
    expect(saved(w)).toEqual(["Winter sale"]);
    await w.setProps({ value: "Winter sale" });

    await text.trigger("focus");
    await text.setValue(" ");
    await text.trigger("blur");
    expect(saved(w)).toEqual(["Winter sale", null]);
    w.unmount();
  });

  it("saves on Enter, not while an IME is choosing a character", async () => {
    const w = mountIt("Text");
    const text = w.get("textarea");
    text.element.focus();
    await text.setValue("Launch");
    await text.trigger("keydown", { key: "Enter", isComposing: true });
    expect(saved(w)).toEqual([]);
    await text.trigger("keydown", { key: "Enter" });
    expect(saved(w)).toEqual(["Launch"]);
    w.unmount();
  });

  it("leaves what is being typed alone when someone else's change comes in, and shows theirs otherwise", async () => {
    const w = mountIt("Text", "Old");
    const text = w.get("textarea");
    await w.setProps({ value: "Theirs" });
    expect(text.element.value).toBe("Theirs");

    await text.trigger("focus");
    await text.setValue("Mine");
    await w.setProps({ value: "Theirs again" });
    expect(text.element.value).toBe("Mine");
    await text.trigger("blur");
    expect(saved(w)).toEqual(["Mine"]);

    // Only looked at: theirs shows after leaving, and isn't put back to what it was.
    await w.setProps({ value: "Mine" });
    await text.trigger("focus");
    await w.setProps({ value: "Newest" });
    await text.trigger("blur");
    expect(text.element.value).toBe("Newest");
    expect(saved(w)).toEqual(["Mine"]);
    w.unmount();
  });

  it("shows a number with thousands and keeps a wrong one to correct", async () => {
    const w = mountIt("Number", "1250.5");
    const input = w.get("input");
    expect(input.element.value).toBe("1,250.5");
    input.element.focus();
    input.element.select(); // as Tab does: typing then replaces it, so focus mustn't rewrite the value
    await input.trigger("focus");
    expect([input.element.selectionStart, input.element.selectionEnd]).toEqual([0, 7]);
    await input.trigger("blur");
    expect(input.element.value).toBe("1,250.5");
    expect(saved(w)).toEqual([]);

    await input.trigger("focus");
    await input.setValue("a lot");
    await input.trigger("blur");
    expect(w.get("[role=alert]").text()).toBe("Enter a number with at most 2 decimals, below a trillion.");
    expect(input.attributes("aria-invalid")).toBe("true");
    expect(input.element.value).toBe("a lot");
    expect(saved(w)).toEqual([]);

    // Emptied after a mistake: that is what is meant, also though it was wrong before.
    await input.trigger("focus");
    await input.setValue("");
    await input.trigger("blur");
    expect(w.find("[role=alert]").exists()).toBe(false);
    expect(saved(w)).toEqual([null]);

    await input.trigger("focus");
    await input.setValue("2.000,75");
    await input.trigger("blur");
    expect(saved(w)).toEqual([null, "2000.75"]);
    expect(input.element.value).toBe("2,000.75");
    w.unmount();
  });

  it("waits for a whole year before saving a date, and says when it can't be right", async () => {
    const w = mountIt("Date");
    const input = w.get("input");
    await input.trigger("focus");
    for (const day of ["0002-12-24", "0020-12-24", "0202-12-24", "2026-12-24"]) {
      input.element.value = day;
      await input.trigger("change");
    }
    expect(saved(w)).toEqual(["2026-12-24"]);
    await w.setProps({ value: "2026-12-24" });
    await input.trigger("blur");

    input.element.value = "0026-12-24";
    await input.trigger("change");
    await input.trigger("blur");
    expect(w.get("[role=alert]").text()).toBe("Enter a whole date, between 1900 and 2200.");
    await w.get("button[aria-label='Clear Budget']").trigger("click");
    expect(saved(w)).toEqual(["2026-12-24", null]);
    await w.setProps({ value: null });
    expect(w.find("[role=alert]").exists()).toBe(false);
    w.unmount();
  });

  it("ticks and unticks a checkbox", async () => {
    const w = mountIt("Checkbox");
    const box = w.get("[role=checkbox]");
    await box.trigger("click");
    await w.setProps({ value: "true" });
    expect(box.attributes("aria-checked")).toBe("true");
    await box.trigger("click");
    expect(saved(w)).toEqual(["true", null]);
    w.unmount();
  });

  it("shows the chosen option, and Empty for none or one that is gone", async () => {
    const w = mountIt("Dropdown", "o2");
    const trigger = w.get("#field-f1");
    expect(trigger.text()).toBe("Web");
    await w.setProps({ value: "gone" });
    expect(trigger.text()).toBe("Empty");
    w.unmount();
  });

  it("is plain text when it can't be changed", () => {
    const shown = (type: CustomFieldType, value: string | null) => {
      const w = mountIt(type, value, false);
      expect(w.find("input, textarea, button").exists()).toBe(false);
      const text = w.text();
      w.unmount();
      return text;
    };
    expect(shown("Text", "<b>x</b>")).toBe("<b>x</b>");
    expect(shown("Number", "1250.5")).toBe("1,250.5");
    expect(shown("Date", "2026-12-24")).toContain("2026");
    expect(shown("Dropdown", "o1")).toBe("Mail");
    expect([shown("Checkbox", "true"), shown("Checkbox", null), shown("Text", null)]).toEqual(["Yes", "No", "None"]);
  });
});
