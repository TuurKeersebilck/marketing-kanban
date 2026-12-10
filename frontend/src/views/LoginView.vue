<script setup lang="ts">
import { computed, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { storeToRefs } from "pinia";
import { Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import WorkspaceLogo from "@/components/layout/WorkspaceLogo.vue";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";
import { useApiCall } from "@/composables/useApiCall";
import { safeRedirect } from "@/router/guards";

const auth = useAuthStore();
const { name, logoUrl } = storeToRefs(useWorkspaceStore());
const route = useRoute();
const router = useRouter();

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
const formError = computed(() =>
  error.value && Object.keys(error.value.fieldErrors).length === 0 ? error.value.message : null,
);
</script>

<template>
  <main class="flex min-h-svh items-center justify-center bg-muted/40 p-4">
    <div class="w-full max-w-sm rounded-xl border bg-card p-6 shadow-sm sm:p-8">
      <div class="mb-6 flex flex-col items-center gap-3 text-center">
        <WorkspaceLogo :name="name" :logo-url="logoUrl" class="size-10" />
        <div>
          <h1 class="text-xl font-semibold tracking-tight">Sign in</h1>
          <p class="text-sm text-muted-foreground">to {{ name }}</p>
        </div>
      </div>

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
          <label for="password" class="text-sm font-medium">Password</label>
          <Input
            id="password"
            v-model="password"
            type="password"
            autocomplete="current-password"
            :aria-invalid="!!(passwordError || fieldError('password'))"
          />
          <p v-if="passwordError || fieldError('password')" class="text-xs text-destructive">
            {{ passwordError ?? fieldError("password") }}
          </p>
        </div>

        <Button type="submit" class="mt-2 w-full" :disabled="loading" data-testid="login-submit">
          <Loader2 v-if="loading" class="size-4 animate-spin" />
          Sign in
        </Button>
      </form>

      <p class="mt-6 text-center text-xs text-muted-foreground">
        No account? Ask your workspace admin for an invite.
      </p>
    </div>
  </main>
</template>
