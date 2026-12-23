<script setup lang="ts">
import { computed, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import PasswordInput from "@/components/auth/PasswordInput.vue";
import AuthCard from "@/components/auth/AuthCard.vue";
import { useAuthStore } from "@/stores/auth";
import { useApiCall } from "@/composables/useApiCall";
import { safeRedirect } from "@/router/guards";
import SignInGate from "@/components/auth/SignInGate.vue";
import OrDivider from "@/components/auth/OrDivider.vue";
import GoogleButton from "@/components/auth/GoogleButton.vue";
import { useGoogleError } from "@/composables/useGoogleError";
import { useWorkspaceStore } from "@/stores/workspace";

const auth = useAuthStore();
const route = useRoute();
const router = useRouter();

const workspace = useWorkspaceStore();
const googleError = useGoogleError();
const returnTo = safeRedirect(route.query.redirect);

const email = ref("");
const password = ref("");
const touched = ref(false);

const emailError = computed(() => (touched.value && !email.value.trim() ? "Enter your email." : null));
const passwordError = computed(() => (touched.value && !password.value ? "Enter your password." : null));

const { execute: login, loading, error } = useApiCall((e: string, p: string) => auth.login(e, p));

async function submit() {
  touched.value = true;
  if (emailError.value || passwordError.value || loading.value) return;
  await login(email.value.trim(), password.value);
  if (auth.isSignedIn) await router.replace(safeRedirect(route.query.redirect));
}

/** Server field errors (malformed email) next to the input, anything else above the form. */
const fieldError = (field: string) => error.value?.fieldErrors[field]?.[0] ?? null;
const formError = computed(() => {
  if (!error.value || Object.keys(error.value.fieldErrors).length > 0) return null;
  // The same for every address, so it doesn't tell who has an account.
  if (error.value.code === "INVALID_CREDENTIALS" && workspace.googleSignIn) return `${error.value.message} If you use Google here, continue with Google instead.`;
  return error.value.message;
});
</script>

<template>
  <AuthCard title="Sign in" subtitle="Welcome back. Use the email your invite was sent to.">
    <SignInGate>
      <div class="flex flex-col gap-5">
        <template v-if="workspace.googleSignIn">
          <GoogleButton :start="{ flow: 'Login', returnTo }" :refused="googleError" />
          <OrDivider>or with your password</OrDivider>
        </template>

        <form class="flex flex-col gap-4" novalidate @submit.prevent="submit">
          <p
            v-if="formError"
            role="alert"
            data-testid="login-error"
            class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive"
          >
            {{ formError }}
          </p>

          <div class="flex flex-col gap-1.5">
            <label for="email" class="text-sm font-medium">Email</label>
            <Input
              id="email"
              v-model="email"
              type="email"
              autocomplete="username"
              autofocus
              :aria-invalid="!!(emailError || fieldError('email'))"
            />
            <p v-if="emailError || fieldError('email')" class="text-xs text-destructive">
              {{ emailError ?? fieldError("email") }}
            </p>
          </div>

          <div class="flex flex-col gap-1.5">
            <div class="flex items-center justify-between">
              <label for="password" class="text-sm font-medium">Password</label>
              <RouterLink
                to="/forgot-password"
                class="text-xs text-muted-foreground hover:text-foreground hover:underline"
              >
                Forgot password?
              </RouterLink>
            </div>
            <PasswordInput
              id="password"
              v-model="password"
              autocomplete="current-password"
              :aria-invalid="!!(passwordError || fieldError('password'))"
            />
            <p v-if="passwordError || fieldError('password')" class="text-xs text-destructive">
              {{ passwordError ?? fieldError("password") }}
            </p>
          </div>

          <Button type="submit" variant="highlight" size="lg" class="mt-2 w-full" :disabled="loading" data-testid="login-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            Sign in
          </Button>
        </form>

        <p v-if="workspace.googleSignIn" class="text-sm text-muted-foreground">
          Have an account, but not with this Google account yet?
          <RouterLink to="/connect-link" class="whitespace-nowrap text-foreground underline underline-offset-4" data-testid="connect-link">Connect Google</RouterLink>
        </p>
      </div>
    </SignInGate>

    <p class="mt-8 border-t pt-5 text-sm text-muted-foreground">
      No account? Ask your workspace admin for an invite.
    </p>
  </AuthCard>
</template>
