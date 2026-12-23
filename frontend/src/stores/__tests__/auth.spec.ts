import { beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { useAuthStore } from "@/stores/auth";
import { authService, type Me } from "@/services/auth";
import { nextTick } from "vue";
import { queryClient } from "@/lib/queryClient";

vi.mock("@/services/auth", () => ({ authService: { login: vi.fn(), logout: vi.fn(), me: vi.fn() } }));

const me: Me = { id: "1", email: "a@example.test", displayName: "Ann", workspaceRole: "Admin", workspacePermissions: ["BoardCreate"], workspaceTimeZone: "Europe/Brussels", avatarUrl: null, hasPassword: true };

describe("auth store", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.resetAllMocks();
  });

  it("fetchMe stores the user, or nobody when the session is gone, and never throws", async () => {
    const auth = useAuthStore();
    vi.mocked(authService.me).mockResolvedValueOnce(me);
    await auth.fetchMe();
    expect(auth.user).toEqual(me);
    expect(auth.checked).toBe(true);

    vi.mocked(authService.me).mockRejectedValueOnce(new Error("401"));
    await auth.fetchMe();
    expect(auth.isSignedIn).toBe(false);
  });

  it("login rethrows so the form can show why", async () => {
    vi.mocked(authService.login).mockRejectedValueOnce(new Error("INVALID_CREDENTIALS"));
    await expect(useAuthStore().login("a@example.test", "x")).rejects.toThrow("INVALID_CREDENTIALS");
  });

  it("logout clears the user even when the request fails", async () => {
    const auth = useAuthStore();
    vi.mocked(authService.login).mockResolvedValueOnce(me);
    await auth.login("a@example.test", "pw");
    vi.mocked(authService.logout).mockRejectedValueOnce(new Error("network"));

    await expect(auth.logout()).rejects.toThrow();
    expect(auth.user).toBeNull();
  });

  it("can() reflects the workspace permissions", async () => {
    const auth = useAuthStore();
    expect(auth.can("BoardCreate")).toBe(false);
    vi.mocked(authService.login).mockResolvedValueOnce(me);
    await auth.login("a@example.test", "pw");
    expect(auth.can("BoardCreate")).toBe(true);
    expect(auth.can("WorkspaceManageUsers")).toBe(false);
  });

  it("forgets everything loaded for the previous user when someone else signs in or nobody is (#166)", async () => {
    const auth = useAuthStore();
    vi.mocked(authService.login).mockResolvedValueOnce(me);
    await auth.login("a@example.test", "pw");
    await nextTick();
    queryClient.setQueryData(["me", "tasks"], { boards: [], tickets: [{ key: "ANN-001" }] });

    vi.mocked(authService.login).mockResolvedValueOnce({ ...me, id: "2", email: "b@example.test" });
    await auth.login("b@example.test", "pw");
    await nextTick();
    expect(queryClient.getQueryData(["me", "tasks"])).toBeUndefined();

    queryClient.setQueryData(["me", "tasks"], { boards: [], tickets: [] });
    auth.clear();
    await nextTick();
    expect(queryClient.getQueryData(["me", "tasks"])).toBeUndefined();
  });
});
