<script setup lang="ts">
import { computed, ref } from "vue";
import { CheckCircle2, Loader2 } from "@lucide/vue";
import AuthCard from "@/components/auth/AuthCard.vue";
import SignInMethodGate from "@/components/auth/SignInMethodGate.vue";
import { Button } from "@/components/ui/button";
import PasswordInput from "@/components/auth/PasswordInput.vue";
import { useApiCall } from "@/composables/useApiCall";
import { useLinkToken } from "@/composables/useLinkToken";
import { assistantsDisconnected, authService } from "@/services/auth";
import { useWorkspaceStore } from "@/stores/workspace";

const workspace = useWorkspaceStore();
const token = useLinkToken();
const password = ref("");
const confirm = ref("");
const touched = ref(false);
const done = ref(false);

const passwordError = computed(() =>
  touched.value && password.value.length < 10 ? "Use at least 10 characters." : null,
);
const confirmError = computed(() =>
  touched.value && confirm.value !== password.value ? "The passwords don't match." : null,
);

const { execute: reset, loading, error } = useApiCall((p: string) => authService.resetPassword(token, p));
/** "Your connected AI assistant was disconnected too…", or "" (#178). */
const assistants = ref("");

async function submit() {
  touched.value = true;
  if (passwordError.value || confirmError.value || loading.value) return;
  const changed = await reset(password.value);
  if (error.value || !changed) return;
  assistants.value = assistantsDisconnected(changed.disconnectedAssistants);
  done.value = true;
}

const fieldError = computed(() => error.value?.fieldErrors.password?.[0] ?? null);
const formError = computed(() => (error.value && !fieldError.value ? error.value.message : null));
</script>

<template>
  <AuthCard :title="workspace.signInMethod === 'Google' ? 'No password needed' : 'Choose a new password'">
    <SignInMethodGate>
      <template #password>
        <div v-if="done" class="flex flex-col gap-5" data-testid="reset-done">
          <span class="flex size-12 items-center justify-center rounded-2xl bg-highlight text-highlight-foreground">
            <CheckCircle2 class="size-6" aria-hidden="true" />
          </span>
          <p class="text-sm text-muted-foreground">
            Your password is changed. You were signed out everywhere; sign in with the new one.
          </p>
          <p v-if="assistants" class="text-sm text-muted-foreground" data-testid="reset-assistants">{{ assistants }}</p>
          <Button variant="highlight" size="lg" as-child class="w-full"><RouterLink to="/login">Sign in</RouterLink></Button>
        </div>

        <div v-else-if="!token" class="flex flex-col gap-5" data-testid="reset-invalid">
          <p class="text-sm text-muted-foreground">
            This link is incomplete. Open it again from the email, or ask for a new one.
          </p>
          <Button variant="outline" size="lg" as-child><RouterLink to="/forgot-password">Ask for a new link</RouterLink></Button>
        </div>

        <form v-else class="flex flex-col gap-4" novalidate @submit.prevent="submit">
          <div
            v-if="formError"
            role="alert"
            class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive"
          >
            {{ formError }}
            <RouterLink v-if="error?.code === 'RESET_TOKEN_INVALID'" to="/forgot-password" class="mt-1 block underline"
              >Ask for a new link</RouterLink
            >
          </div>
          <div class="flex flex-col gap-1.5">
            <label for="password" class="text-sm font-medium">New password</label>
            <PasswordInput
              id="password"
              v-model="password"
              autocomplete="new-password"
              autofocus
              :aria-invalid="!!(passwordError || fieldError)"
            />
            <p v-if="passwordError || fieldError" class="text-xs text-destructive">
              {{ passwordError ?? fieldError }}
            </p>
            <p v-else class="text-xs text-muted-foreground">At least 10 characters.</p>
          </div>
          <div class="flex flex-col gap-1.5">
            <label for="confirm" class="text-sm font-medium">Repeat password</label>
            <PasswordInput
              id="confirm"
              v-model="confirm"
              autocomplete="new-password"
              :aria-invalid="!!confirmError"
            />
            <p v-if="confirmError" class="text-xs text-destructive">
              {{ confirmError }}
            </p>
          </div>
          <Button type="submit" variant="highlight" size="lg" class="mt-2 w-full" :disabled="loading" data-testid="reset-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            Save password
          </Button>
        </form>
      </template>
    </SignInMethodGate>
  </AuthCard>
</template>
