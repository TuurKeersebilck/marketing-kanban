import { defineStore } from "pinia";
import { computed, ref, watch } from "vue";
import { useWorkspaceStore } from "./workspace";
import { restartLive } from "@/services/live";
import { toApiError } from "@/lib/apiError";
import { queryClient } from "@/lib/queryClient";
import { authService, type Me, type WorkspacePermission } from "@/services/auth";

/** Who is signed in. `checked` is false until the first /auth/me answer, so guards can wait for it. */
export const useAuthStore = defineStore("auth", () => {
  const user = ref<Me | null>(null);
  const checked = ref(false);

  const isSignedIn = computed(() => user.value !== null);

  // Sign-out and an expired session reload the page today, which empties every store; this also
  // covers any future in-app switch of user, so nobody sees the previous user's boards.
  watch(() => user.value?.id, (id, previous) => {
    if (id === previous) return;
    useWorkspaceStore().resetBoards();
    // Nothing the previous user loaded may show; running requests are cancelled too. Not on the first
    // sign-in: nothing is loaded yet, and the router may just have started this user's page data.
    if (previous !== undefined) queryClient.clear();
    if (previous) void restartLive(); // the hub connection is still the previous user's
  });

  /** Asks the server whether the cookie is still a valid session. Never throws. */
  async function fetchMe() {
    try {
      user.value = await authService.me();
    } catch {
      user.value = null;
    } finally {
      checked.value = true;
    }
  }

  /**
   * After a refused request: does this browser have a session of the same person? Someone else's doesn't count: nothing of
   * this page may be sent as them. Undefined when it can't be asked now, such as without a connection.
   */
  async function stillSignedIn(): Promise<boolean | undefined> {
    const id = user.value?.id;
    if (id === undefined) return false;
    try {
      return (await authService.me()).id === id;
    } catch (e) {
      return toApiError(e).status === 401 ? false : undefined;
    }
  }

  /** Throws the API error (wrong credentials, too many attempts) for the login form to show. */
  async function login(email: string, password: string) {
    user.value = await authService.login(email, password);
    checked.value = true;
  }

  /** Signed out locally even when the request fails: the user asked to leave. */
  async function logout() {
    try {
      await authService.logout();
    } finally {
      clear();
    }
  }

  function clear() {
    user.value = null;
  }

  /** For showing or hiding actions only: the backend checks every permission itself. */
  const can = (permission: WorkspacePermission) => user.value?.workspacePermissions.includes(permission) ?? false;

  return { user, checked, isSignedIn, fetchMe, stillSignedIn, login, logout, clear, can };
});
