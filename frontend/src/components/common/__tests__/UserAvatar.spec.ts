import { describe, expect, it } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import UserAvatar from "@/components/common/UserAvatar.vue";

describe("UserAvatar", () => {
  it("shows the initials without a picture", async () => {
    const wrapper = mount(UserAvatar, { props: { name: "Ann Peeters", url: null } });
    await flushPromises();

    expect(wrapper.text()).toBe("AP");
    expect(wrapper.find("img").exists()).toBe(false);
  });

  it("keeps the initials until the picture has loaded", async () => {
    // Reka adds the <img> only once the browser has loaded it (happy-dom loads nothing); the real load and the
    // fallback on a broken picture are checked in a browser (PR #140).
    const wrapper = mount(UserAvatar, { props: { name: "Ann Peeters", url: "/api/users/ann/avatar?v=2" } });
    await flushPromises();

    expect(wrapper.text()).toBe("AP");
  });
});
