import { flushPromises, mount, RouterLinkStub, type VueWrapper } from "@vue/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { nextTick } from "vue";
import CalendarFeedSection from "../CalendarFeedSection.vue";
import HelpLink from "@/help/HelpLink.vue";
import { headingAnchor } from "@/help/search";
import { HELP_SOURCES } from "@/help/topics";
import { calendarFeedService } from "@/services/calendarFeed";

vi.mock("@/services/calendarFeed", () => ({ calendarFeedService: { since: vi.fn(), newAddress: vi.fn(), turnOff: vi.fn() } }));
const copyText = vi.hoisted(() => vi.fn());
vi.mock("@/lib/ticketLink", async (original) => ({ ...(await original<object>()), copyText }));
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const ADDRESS = "https://kanban.example.test/api/calendar/feed/abc.ics";
let wrapper: VueWrapper;
const has = (id: string) => wrapper.find(`[data-testid=${id}]`).exists();
const click = async (id: string) => {
  await wrapper.get(`[data-testid=${id}]`).trigger("click");
  await settle();
};
/** In the dialog, which is outside the wrapper. */
const inBody = (id: string) => document.body.querySelector<HTMLElement>(`[data-testid=${id}]`)!;
async function settle() {
  await flushPromises();
  await new Promise((r) => setTimeout(r));
  await nextTick();
}
async function show(since: string | null) {
  vi.mocked(calendarFeedService.since).mockResolvedValue(since);
  wrapper = mount(CalendarFeedSection, { attachTo: document.body, global: { stubs: { RouterLink: RouterLinkStub } } });
  await settle();
}

describe("Calendar feed in Settings (#260)", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    vi.mocked(calendarFeedService.newAddress).mockResolvedValue({ address: ADDRESS, since: "2027-01-04T09:30:00Z" });
    vi.mocked(calendarFeedService.turnOff).mockResolvedValue(true);
    copyText.mockResolvedValue(true);
  });
  afterEach(() => wrapper.unmount());

  it("is off at first, and says what others can see before you turn it on", async () => {
    await show(null);
    expect(has("feed-off")).toBe(true);
    expect(has("feed-address") || has("feed-renew") || has("feed-end")).toBe(false);
    const notes = wrapper.get("[data-testid=feed-notes]").text();
    for (const text of ["only the title and the due date", "keeps a copy", "Anyone with the address can read it", "more than a day", "turns the feed off"]) expect(notes).toContain(text);
  });

  it("opens the help at the part about it", async () => {
    await show(null);
    const { path, hash } = wrapper.getComponent(HelpLink).getComponent(RouterLinkStub).props("to") as { path: string; hash: string };
    expect(path).toBe("/help/finding");
    const page = (await HELP_SOURCES.finding()).default;
    expect([...page.matchAll(/<h3>(.*?)<\/h3>/g)].map((h) => `#${headingAnchor(h[1]!)}`)).toContain(hash);
  });

  it("shows the address once it is on, ready to copy", async () => {
    await show(null);
    await click("feed-start");
    const field = wrapper.get<HTMLInputElement>("[data-testid=feed-address]").element;
    expect(field.value).toBe(ADDRESS);
    expect(document.activeElement).toBe(field);
    expect(wrapper.get("[data-testid=feed-new]").text()).toContain("only once");
    expect(wrapper.findAll("[data-testid=feed-steps] dt").map((e) => e.text())).toEqual(["Google Calendar", "Outlook", "Apple Calendar"]);
    await click("feed-copy");
    expect(copyText).toHaveBeenCalledExactlyOnceWith(ADDRESS);
    expect(success).toHaveBeenCalledWith("Address copied");
    copyText.mockResolvedValue(false);
    await click("feed-copy");
    expect(error).toHaveBeenCalledWith("Couldn't copy. Select the address and copy it yourself.");
  });

  it("can't show the address later, and asks before it replaces it", async () => {
    await show("2027-01-04T09:30:00Z");
    expect(wrapper.get("[data-testid=feed-on]").text()).toContain("can't show it again");
    expect(has("feed-address") || has("feed-start")).toBe(false);
    await click("feed-renew");
    expect(document.body.querySelector("[role=alertdialog]")!.textContent).toContain("stops working at once");
    expect(calendarFeedService.newAddress).not.toHaveBeenCalled();
    inBody("feed-confirm").click();
    await settle();
    expect(document.body.querySelector("[role=alertdialog]")).toBeNull();
    expect(document.activeElement).toBe(wrapper.get("[data-testid=feed-address]").element);
  });

  it("turns off after asking, and can be turned on again", async () => {
    await show(null);
    await click("feed-start");
    await click("feed-end");
    inBody("feed-confirm").click();
    await settle();
    expect(calendarFeedService.turnOff).toHaveBeenCalledOnce();
    expect(success).toHaveBeenCalledWith("Calendar feed turned off");
    expect(has("feed-off") && !has("feed-address") && !has("feed-end")).toBe(true);
    expect(document.activeElement).toBe(wrapper.get("[data-testid=feed-start]").element);
  });

  it("keeps what there was when it fails", async () => {
    await show("2027-01-04T09:30:00Z");
    vi.mocked(calendarFeedService.turnOff).mockRejectedValue(new Error("offline"));
    await click("feed-end");
    inBody("feed-confirm").click();
    await settle();
    expect(error).toHaveBeenCalledOnce();
    expect(document.body.querySelector("[role=alertdialog]")).not.toBeNull();
    expect(has("feed-on")).toBe(true);
  });

  it("offers to try again when it can't be read", async () => {
    vi.mocked(calendarFeedService.since).mockRejectedValueOnce(new Error("offline"));
    wrapper = mount(CalendarFeedSection, { global: { stubs: { RouterLink: RouterLinkStub } } });
    await settle();
    expect(has("feed-off") || has("feed-start")).toBe(false);
    vi.mocked(calendarFeedService.since).mockResolvedValue(null);
    await wrapper.findAll("button").find((b) => /again/i.test(b.text()))!.trigger("click");
    await settle();
    expect(has("feed-start")).toBe(true);
  });
});
