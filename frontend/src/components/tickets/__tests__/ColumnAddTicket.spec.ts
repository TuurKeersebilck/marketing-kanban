import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ColumnAddTicket from "@/components/tickets/ColumnAddTicket.vue";
import { ticketService, type Ticket } from "@/services/tickets";

vi.mock("@/services/tickets", async (orig) => ({
  ...(await orig<typeof import("@/services/tickets")>()),
  ticketService: { create: vi.fn() },
}));
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success: vi.fn(), error }) }));

const created = (title: string, number: number) => ({ id: `t${number}`, title, number, key: `SOC-00${number}` }) as Ticket;

function mountAdd() {
  return mount(ColumnAddTicket, { props: { boardId: "b1", columnId: "todo", columnName: "To Do" }, attachTo: document.body });
}

describe("ColumnAddTicket", () => {
  beforeEach(() => vi.clearAllMocks());

  it("creates a ticket on Enter with one click to open, and stays open for the next", async () => {
    vi.mocked(ticketService.create).mockImplementation(async (_b, _c, title) => created(title, title === "First" ? 1 : 2));
    const wrapper = mountAdd();

    await wrapper.get("[data-testid=add-ticket]").trigger("click");
    const input = wrapper.get("[data-testid=add-ticket-input]");
    await input.setValue(" First ");
    await input.trigger("keydown", { key: "Enter" });
    await input.setValue("Second");
    await input.trigger("keydown", { key: "Enter" });
    await flushPromises();

    expect(vi.mocked(ticketService.create).mock.calls).toEqual([["b1", "todo", "First"], ["b1", "todo", "Second"]]);
    expect(wrapper.emitted("created")?.map(([t]) => (t as Ticket).title)).toEqual(["First", "Second"]);
    expect((input.element as HTMLInputElement).value).toBe("");
    expect(wrapper.find("[data-testid=add-ticket-input]").exists()).toBe(true);
    wrapper.unmount();
  });

  it("ignores an empty title and closes on Escape", async () => {
    const wrapper = mountAdd();

    await wrapper.get("[data-testid=add-ticket]").trigger("click");
    const input = wrapper.get("[data-testid=add-ticket-input]");
    await input.setValue("   ");
    await input.trigger("keydown", { key: "Enter" });
    await input.trigger("keydown", { key: "Escape" });

    expect(ticketService.create).not.toHaveBeenCalled();
    expect(wrapper.find("[data-testid=add-ticket-input]").exists()).toBe(false);
    wrapper.unmount();
  });

  it("gives the title back when the create fails", async () => {
    vi.mocked(ticketService.create).mockRejectedValue({
      isAxiosError: true,
      response: { status: 403, data: { code: "FORBIDDEN", message: "You can't do that here." } },
    });
    const wrapper = mountAdd();

    await wrapper.get("[data-testid=add-ticket]").trigger("click");
    const input = wrapper.get("[data-testid=add-ticket-input]");
    await input.setValue("Draft");
    await input.trigger("keydown", { key: "Enter" });
    await flushPromises();

    expect(error).toHaveBeenCalledWith("You can't do that here.");
    expect((input.element as HTMLInputElement).value).toBe("Draft");
    wrapper.unmount();
  });
});
