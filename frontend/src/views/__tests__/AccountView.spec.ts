import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import { createPinia, setActivePinia } from "pinia";
import { AxiosError, AxiosHeaders } from "axios";
import AccountView from "@/views/AccountView.vue";
import { authService } from "@/services/auth";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";

vi.mock("@/services/auth", async (orig) => ({
  ...(await orig<typeof import("@/services/auth")>()),
  authService: { updateMe: vi.fn(), changePassword: vi.fn(), uploadAvatar: vi.fn(), removeAvatar: vi.fn() },
}));
// The browser does the cropping (canvas); happy-dom has none, so the scaled picture is faked.
vi.mock("@/lib/avatarImage", async (orig) => ({
  ...(await orig<typeof import("@/lib/avatarImage")>()),
  toAvatar: vi.fn(),
}));
import { toAvatar } from "@/lib/avatarImage";
vi.mock("@/services/mcp", () => ({ mcpService: { mine: vi.fn() } })); // its own section, tested apart
const success = vi.fn();
const error = vi.fn();
vi.mock("@/composables/useAppToast", () => ({ useAppToast: () => ({ success, error }) }));

const me = { id: "ann", email: "ann@example.test", displayName: "Ann", workspaceRole: "Member", workspacePermissions: [], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true };

/** A 400 with field errors, the shape the API sends. */
const fieldError = (field: string, message: string) =>
  new AxiosError("Bad Request", "ERR_BAD_REQUEST", undefined, undefined, {
    status: 400, statusText: "", headers: {}, config: { headers: new AxiosHeaders() },
    data: { code: "VALIDATION_FAILED", message: "Some fields are invalid.", errors: { [field]: [message] } },
  });

describe("AccountView", () => {
  beforeEach(() => {
    vi.resetAllMocks();
    setActivePinia(createPinia());
    useAuthStore().user = { ...me } as never;
    useWorkspaceStore().googleSignIn = false;
  });

  const mountView = () => mount(AccountView, { global: { stubs: { SettingsNav: true } } });

  it("saves the name on blur and updates the signed-in user", async () => {
    vi.mocked(authService.updateMe).mockResolvedValue({ ...me, displayName: "Ann Peeters" } as never);
    const wrapper = mountView();
    const input = wrapper.get("[data-testid=account-name]");

    await input.setValue("  Ann Peeters ");
    await input.trigger("blur");
    await flushPromises();

    expect(authService.updateMe).toHaveBeenCalledWith("Ann Peeters");
    expect(useAuthStore().user?.displayName).toBe("Ann Peeters");
    expect(success).toHaveBeenCalledWith("Name saved");
  });

  /** Picks a file in the hidden input, as the "Add picture" button lets you. */
  async function pick(wrapper: ReturnType<typeof mountView>, file: File) {
    const input = wrapper.get("[data-testid=account-picture-input]");
    Object.defineProperty(input.element, "files", { value: [file], configurable: true });
    await input.trigger("change");
    await flushPromises();
  }

  it("scales a picked image down, uploads it and shows the new picture", async () => {
    const scaled = new Blob(["webp"], { type: "image/webp" });
    vi.mocked(toAvatar).mockResolvedValue(scaled);
    vi.mocked(authService.uploadAvatar).mockResolvedValue({ ...me, avatarUrl: "/api/users/ann/avatar?v=1" } as never);
    const wrapper = mountView();
    expect(wrapper.get("[data-testid=account-picture-upload]").text()).toContain("Add picture");
    expect(wrapper.find("[data-testid=account-picture-remove]").exists()).toBe(false);

    const photo = new File(["jpeg"], "holiday.jpg", { type: "image/jpeg" });
    await pick(wrapper, photo);

    expect(toAvatar).toHaveBeenCalledWith(photo);
    expect(authService.uploadAvatar).toHaveBeenCalledWith(scaled); // the scaled one, never the original
    expect(useAuthStore().user?.avatarUrl).toBe("/api/users/ann/avatar?v=1");
    expect(success).toHaveBeenCalledWith("Picture saved");
    expect(wrapper.get("[data-testid=account-picture-upload]").text()).toContain("Change picture");
    expect(wrapper.find("[data-testid=account-picture-remove]").exists()).toBe(true);
  });

  it("refuses a file that isn't an image, or one the browser can't open, without uploading", async () => {
    const wrapper = mountView();
    await pick(wrapper, new File(["%PDF"], "cv.pdf", { type: "application/pdf" }));
    expect(error).toHaveBeenCalledWith("Choose an image.");

    vi.mocked(toAvatar).mockRejectedValue(new Error("decode"));
    await pick(wrapper, new File(["?"], "odd.heic", { type: "image/heic" }));
    expect(error).toHaveBeenCalledWith("This image can't be opened. Try a PNG or JPEG.");

    expect(authService.uploadAvatar).not.toHaveBeenCalled();
  });

  it("removes the picture, back to initials", async () => {
    useAuthStore().user = { ...me, avatarUrl: "/api/users/ann/avatar?v=1" } as never;
    vi.mocked(authService.removeAvatar).mockResolvedValue({ ...me, avatarUrl: null } as never);
    const wrapper = mountView();

    await wrapper.get("[data-testid=account-picture-remove]").trigger("click");
    await flushPromises();

    expect(useAuthStore().user?.avatarUrl).toBeNull();
    expect(success).toHaveBeenCalledWith("Picture removed");
    expect(wrapper.find("[data-testid=account-picture-remove]").exists()).toBe(false);
  });

  it("does not save an unchanged or empty name", async () => {
    const wrapper = mountView();
    const input = wrapper.get("[data-testid=account-name]");
    await input.trigger("blur");
    await input.setValue("  ");
    await input.trigger("blur");
    await flushPromises();

    expect(authService.updateMe).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("Enter your name.");
  });

  it("a name the server refused can be fixed and saved", async () => {
    vi.mocked(authService.updateMe)
      .mockRejectedValueOnce(fieldError("displayName", "Not allowed."))
      .mockResolvedValue({ ...me, displayName: "Ann P" } as never);
    const wrapper = mountView();
    const input = wrapper.get("[data-testid=account-name]");
    await input.setValue("Bad name");
    await input.trigger("blur");
    await flushPromises();
    expect(wrapper.text()).toContain("Not allowed.");

    await input.setValue("Ann P");
    await input.trigger("blur");
    await flushPromises();

    expect(authService.updateMe).toHaveBeenLastCalledWith("Ann P");
    expect(wrapper.text()).not.toContain("Not allowed.");
  });

  it("checks the password form before sending", async () => {
    const wrapper = mountView();
    await wrapper.get("[data-testid=account-new]").setValue("short");
    await wrapper.get("[data-testid=account-confirm]").setValue("other");
    await wrapper.get("form").trigger("submit");
    await flushPromises();

    expect(authService.changePassword).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain("Enter your current password.");
    expect(wrapper.text()).toContain("Use at least 10 characters.");
    expect(wrapper.text()).toContain("The passwords don't match.");
  });

  it("changes the password and clears the form", async () => {
    vi.mocked(authService.changePassword).mockResolvedValue({ disconnectedAssistants: 0, calendarFeedEnded: false });
    const wrapper = mountView();
    await wrapper.get("[data-testid=account-current]").setValue("old passphrase");
    await wrapper.get("[data-testid=account-new]").setValue("new passphrase!");
    await wrapper.get("[data-testid=account-confirm]").setValue("new passphrase!");
    await wrapper.get("form").trigger("submit");
    await flushPromises();

    expect(authService.changePassword).toHaveBeenCalledWith("old passphrase", "new passphrase!");
    expect((wrapper.get("[data-testid=account-current]").element as HTMLInputElement).value).toBe("");
    expect(success).toHaveBeenCalledWith("Password changed. Other devices were signed out.", undefined);
  });

  it("says when the change disconnected a connected AI assistant (#178)", async () => {
    vi.mocked(authService.changePassword).mockResolvedValue({ disconnectedAssistants: 1, calendarFeedEnded: false });
    const wrapper = mountView();
    await wrapper.get("[data-testid=account-current]").setValue("old passphrase");
    await wrapper.get("[data-testid=account-new]").setValue("new passphrase!");
    await wrapper.get("[data-testid=account-confirm]").setValue("new passphrase!");
    await wrapper.get("form").trigger("submit");
    await flushPromises();

    expect(success).toHaveBeenCalledWith(
      "Password changed. Other devices were signed out.",
      "Your connected AI assistant was disconnected too: connect it again under Settings, AI assistants.",
    );
  });

  it("shows a wrong current password next to the field", async () => {
    vi.mocked(authService.changePassword).mockRejectedValue(fieldError("currentPassword", "This is not your current password."));
    const wrapper = mountView();
    await wrapper.get("[data-testid=account-current]").setValue("wrong one");
    await wrapper.get("[data-testid=account-new]").setValue("new passphrase!");
    await wrapper.get("[data-testid=account-confirm]").setValue("new passphrase!");
    await wrapper.get("form").trigger("submit");
    await flushPromises();

    expect(wrapper.text()).toContain("This is not your current password.");
    expect(wrapper.find("[role=alert]").exists()).toBe(false);
    expect(success).not.toHaveBeenCalled();
  });
});
