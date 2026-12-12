import { mount } from "@vue/test-utils";
import { describe, expect, it } from "vitest";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";

describe("state components", () => {
  it("EmptyState shows title, description and the action slot", () => {
    const wrapper = mount(EmptyState, {
      props: { title: "No tickets", description: "Create one to get started." },
      slots: { default: "<button>New ticket</button>" },
    });

    expect(wrapper.text()).toContain("No tickets");
    expect(wrapper.text()).toContain("Create one to get started.");
    expect(wrapper.find("button").text()).toBe("New ticket");
  });

  it("ErrorState is announced as an alert and emits retry", async () => {
    const wrapper = mount(ErrorState, { props: { message: "Can't reach the server." } });

    expect(wrapper.attributes("role")).toBe("alert");
    await wrapper.find("button").trigger("click");
    expect(wrapper.emitted("retry")).toHaveLength(1);
  });

  it("ErrorState hides the retry button when not retryable", () => {
    const wrapper = mount(ErrorState, { props: { message: "Gone.", retryable: false } });

    expect(wrapper.find("button").exists()).toBe(false);
  });

  it("LoadingState renders the requested rows and is marked busy", () => {
    const wrapper = mount(LoadingState, { props: { rows: 5 } });

    expect(wrapper.attributes("aria-busy")).toBe("true");
    expect(wrapper.findAll("[data-slot='skeleton']")).toHaveLength(5);
  });
});
