import { describe, expect, it } from "vitest";
import { mount } from "@vue/test-utils";
import TicketBadges from "@/components/tickets/TicketBadges.vue";
import type { TicketBadges as Badges } from "@/services/tickets";

const badges = (over: Partial<Badges> = {}): Badges => ({
  hasDescription: false, checklistDone: 0, checklistTotal: 0, comments: 0, attachments: 0, ...over,
});

describe("TicketBadges", () => {
  it("shows nothing for an empty ticket", () => {
    expect(mount(TicketBadges, { props: { badges: badges() } }).find("[data-testid=ticket-badges]").exists()).toBe(false);
    expect(mount(TicketBadges, { props: {} }).find("[data-testid=ticket-badges]").exists()).toBe(false);
  });

  it("shows each kind with a readable label", () => {
    const wrapper = mount(TicketBadges, {
      props: { badges: badges({ hasDescription: true, checklistDone: 1, checklistTotal: 3, comments: 2, attachments: 1 }) },
    });

    expect(wrapper.get("[data-testid=badge-description]").attributes("title")).toBe("Has a description");
    const checklist = wrapper.get("[data-testid=badge-checklist]");
    expect(checklist.text()).toContain("1/3");
    expect(checklist.attributes("title")).toBe("Checklist: 1 of 3 done");
    expect(checklist.classes()).not.toContain("bg-emerald-500/15");
    expect(wrapper.get("[data-testid=badge-comments]").attributes("title")).toBe("2 comments");
    expect(wrapper.get("[data-testid=badge-attachments]").attributes("title")).toBe("1 file");
  });

  it("marks a finished checklist", () => {
    const wrapper = mount(TicketBadges, { props: { badges: badges({ checklistDone: 2, checklistTotal: 2 }) } });
    expect(wrapper.get("[data-testid=badge-checklist]").classes()).toContain("bg-emerald-500/15");
    expect(wrapper.find("[data-testid=badge-description]").exists()).toBe(false);
  });
});
