import { describe, expect, it, vi } from "vitest";
import { defineComponent, ref } from "vue";
import { mount } from "@vue/test-utils";
import PasswordInput from "@/components/auth/PasswordInput.vue";

// A form around the field, as in the views: Enter submits it, the toggle must not.
function mountInForm(onSubmit = vi.fn()) {
  const Host = defineComponent({
    components: { PasswordInput },
    setup: () => ({ value: ref("secret-pass"), onSubmit }),
    template: `<form @submit.prevent="onSubmit"><PasswordInput id="pw" v-model="value" autocomplete="current-password" data-testid="pw" aria-invalid="true" /><button type="submit">Go</button></form>`,
  });
  return { wrapper: mount(Host, { attachTo: document.body }), onSubmit };
}

describe("PasswordInput", () => {
  it("hides the password until the toggle is pressed, and hides it again on a second press", async () => {
    const { wrapper } = mountInForm();
    const input = wrapper.find("#pw");
    const toggle = wrapper.find("[data-testid=password-toggle]");
    expect(input.attributes("type")).toBe("password");
    expect(toggle.attributes("aria-label")).toBe("Show password");
    expect(toggle.attributes("aria-pressed")).toBe("false");

    await toggle.trigger("click");
    expect(input.attributes("type")).toBe("text");
    expect(toggle.attributes("aria-label")).toBe("Hide password");
    expect(toggle.attributes("aria-pressed")).toBe("true");

    await toggle.trigger("click");
    expect(input.attributes("type")).toBe("password");
    wrapper.unmount();
  });

  it("puts id, autocomplete, aria-invalid and test ids on the input itself, and keeps the value two-way", async () => {
    const { wrapper } = mountInForm();
    const input = wrapper.find("#pw");
    expect(input.element.tagName).toBe("INPUT");
    expect(input.attributes("autocomplete")).toBe("current-password");
    expect(input.attributes("aria-invalid")).toBe("true");
    expect(input.attributes("data-testid")).toBe("pw");
    expect((input.element as HTMLInputElement).value).toBe("secret-pass");

    await input.setValue("other-pass-1");
    expect((wrapper.vm as unknown as { value: string }).value).toBe("other-pass-1");
    wrapper.unmount();
  });

  it("doesn't submit the form when the toggle is pressed", async () => {
    const { wrapper, onSubmit } = mountInForm();
    await wrapper.find("[data-testid=password-toggle]").trigger("click");
    expect(onSubmit).not.toHaveBeenCalled();
    expect(wrapper.find("[data-testid=password-toggle]").attributes("type")).toBe("button");
    wrapper.unmount();
  });
});
