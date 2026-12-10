import { defineStore } from "pinia";
import { computed, ref } from "vue";
import { authService, type Me, type WorkspacePermission } from "@/services/auth";

/** Who is signed in. `checked` is false until the first /auth/me answer, so guards can wait for it. */
export const useAuthStore = defineStore("auth", () => {
  const user = ref<Me | null>(null);
  const checked = ref(false);

  const isSignedIn = computed(() => user.value !== null);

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

  return { user, checked, isSignedIn, fetchMe, login, logout, clear, can };
});
