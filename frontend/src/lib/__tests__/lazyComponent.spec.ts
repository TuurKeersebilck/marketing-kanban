import { describe, expect, it, vi } from "vitest";
import { h, type Component } from "vue";
import { flushPromises, mount } from "@vue/test-utils";
import { lazyComponent } from "@/lib/lazyComponent";
import { browser } from "@/lib/browser";

/** In a page, as in the app: Test Utils can't look into a lazy component at the root. */
const inPage = (Part: Component) => mount({ render: () => h("section", [h(Part)]) });

describe("a part of a page that loads later (#218)", () => {
  it("says so in its place when its file is gone, and reloads only when asked", async () => {
    vi.spyOn(console, "error").mockImplementation(() => {});
    const reload = vi.spyOn(browser, "reload").mockImplementation(() => {});
    const wrapper = inPage(lazyComponent(() => Promise.reject(new TypeError("Failed to fetch dynamically imported module"))));
    await flushPromises();

    expect(wrapper.get("[role=alert]").text()).toContain("couldn't be loaded");
    expect(reload).not.toHaveBeenCalled();
    await wrapper.get("button").trigger("click");
    expect(reload).toHaveBeenCalledOnce();
  });

  it("shows the part once it is there", async () => {
    const wrapper = inPage(lazyComponent(() => Promise.resolve({ __esModule: true, default: { template: "<p>Editor</p>" } })));
    await flushPromises();
    expect(wrapper.text()).toBe("Editor");
  });
});
