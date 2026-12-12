import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createMemoryHistory, createRouter } from "vue-router";
import type { Inbox, InboxItem } from "@/services/inbox";

const svc = vi.hoisted(() => ({ get: vi.fn(), read: vi.fn(), readAll: vi.fn() }));
vi.mock("@/services/inbox", () => ({ inboxService: svc }));
const live = vi.hoisted(() => ({ changed: undefined as undefined | (() => void), stop: vi.fn() }));
vi.mock("@/services/live", () => ({
  watchInbox: (cb: () => void) => {
    live.changed = cb;
    return live.stop;
  },
}));
const toast = vi.hoisted(() => ({ error: vi.fn() }));
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => toast }));

import NotificationBell from "@/components/layout/NotificationBell.vue";

const item = (id: string, ticket: string, over: Partial<InboxItem> = {}): InboxItem => ({
  id, event: "Commented", text: `commented: “${id}”`, actor: { id: "u1", displayName: "Bea" },
  boardId: "b1", boardPrefix: "SOC", ticketId: ticket, ticketKey: `SOC-00${ticket}`, ticketTitle: `Ticket ${ticket}`,
  createdAt: new Date().toISOString(), read: false, ...over,
});
const inbox = (items: InboxItem[], unread = items.filter((i) => !i.read).length): Inbox => ({ unread, items });

async function mountBell() {
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: "/:p(.*)*", component: { template: "<div />" } }] });
  await router.push("/");
  const wrapper = mount(NotificationBell, { global: { plugins: [router] }, attachTo: document.body });
  await flushPromises();
  return { wrapper, router };
}
const menu = () => document.querySelector("[data-testid=bell-menu]");
async function openMenu(wrapper: Awaited<ReturnType<typeof mountBell>>["wrapper"]) {
  await wrapper.get("[data-testid=bell]").trigger("keydown", { key: "Enter" }); // happy-dom: the keyboard path
  await flushPromises();
  expect(menu()).not.toBeNull();
}

describe("NotificationBell (#95)", () => {
  beforeEach(() => {
    svc.get.mockReset();
    svc.read.mockReset().mockResolvedValue(undefined);
    svc.readAll.mockReset().mockResolvedValue(undefined);
    toast.error.mockReset();
  });
  afterEach(() => (document.body.innerHTML = ""));

  it("shows the unread count, 99+ past 99, and nothing when all is read", async () => {
    svc.get.mockResolvedValue(inbox([item("a", "1")], 3));
    const { wrapper } = await mountBell();
    expect(wrapper.get("[data-testid=bell-count]").text()).toBe("3");
    expect(wrapper.get("[data-testid=bell]").attributes("aria-label")).toBe("Notifications, 3 unread");

    svc.get.mockResolvedValue(inbox([], 120));
    live.changed!();
    await flushPromises();
    expect(wrapper.get("[data-testid=bell-count]").text()).toBe("99+");

    svc.get.mockResolvedValue(inbox([], 0));
    live.changed!();
    await flushPromises();
    expect(wrapper.find("[data-testid=bell-count]").exists()).toBe(false);
    wrapper.unmount();
    expect(live.stop).toHaveBeenCalled();
  });

  it("lists who did what on which ticket, and opening one goes to the ticket and reads its ticket's others", async () => {
    svc.get.mockResolvedValue(inbox([item("a", "1"), item("b", "2"), item("c", "1")]));
    const { wrapper, router } = await mountBell();
    await openMenu(wrapper);

    const first = document.querySelector("[data-testid=bell-item-a]") as HTMLElement;
    expect(first.textContent).toContain("SOC-001");
    expect(first.textContent).toContain("Ticket 1");
    expect(first.textContent).toContain("Bea commented: “a”");

    first.click();
    await flushPromises();

    expect(router.currentRoute.value.fullPath).toBe("/b/SOC/SOC-001");
    expect(svc.read).toHaveBeenCalledWith("a");
    expect(wrapper.get("[data-testid=bell-count]").text()).toBe("1"); // only SOC-002's is left
    wrapper.unmount();
  });

  it("a reminder has no actor: its text stands alone", async () => {
    svc.get.mockResolvedValue(inbox([item("r", "1", { event: "DueToday", actor: null, text: "Due today" })]));
    const { wrapper } = await mountBell();
    await openMenu(wrapper);
    const row = document.querySelector("[data-testid=bell-item-r]") as HTMLElement;
    expect(row.textContent).toContain("Due today");
    expect(row.textContent).not.toContain("Bea");
    wrapper.unmount();
  });

  it("mark all as read clears the count, and puts it back when the server refuses", async () => {
    svc.get.mockResolvedValue(inbox([item("a", "1"), item("b", "2")]));
    const { wrapper } = await mountBell();
    await openMenu(wrapper);

    svc.readAll.mockRejectedValueOnce(new Error("offline"));
    (document.querySelector("[data-testid=bell-read-all]") as HTMLElement).click();
    await flushPromises();
    expect(wrapper.get("[data-testid=bell-count]").text()).toBe("2"); // read again from the server
    expect(toast.error).toHaveBeenCalled();

    svc.get.mockResolvedValue(inbox([item("a", "1", { read: true }), item("b", "2", { read: true })]));
    (document.querySelector("[data-testid=bell-read-all]") as HTMLElement).click();
    await flushPromises();
    expect(wrapper.find("[data-testid=bell-count]").exists()).toBe(false);
    expect(svc.readAll).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });

  it("an empty inbox says what will show up there", async () => {
    svc.get.mockResolvedValue(inbox([]));
    const { wrapper } = await mountBell();
    await openMenu(wrapper);
    expect(document.querySelector("[data-testid=bell-empty]")?.textContent).toContain("mentions and reminders");
    wrapper.unmount();
  });

  it("a change while reading reads once more, so the newest answer wins", async () => {
    let resolveFirst!: (v: Inbox) => void;
    svc.get.mockImplementationOnce(() => new Promise<Inbox>((r) => (resolveFirst = r)));
    const { wrapper } = await mountBell();
    svc.get.mockResolvedValue(inbox([item("new", "1")]));
    live.changed!(); // arrives while the first read is still out
    resolveFirst(inbox([], 0));
    await flushPromises();
    expect(svc.get).toHaveBeenCalledTimes(2);
    expect(wrapper.get("[data-testid=bell-count]").text()).toBe("1");
    wrapper.unmount();
  });
});
