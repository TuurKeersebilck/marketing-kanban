<script setup lang="ts">
import { computed, ref } from "vue";
import { Loader2, MailCheck } from "@lucide/vue";
import AuthCard from "@/components/auth/AuthCard.vue";
import SignInMethodGate from "@/components/auth/SignInMethodGate.vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { useApiCall } from "@/composables/useApiCall";
import { authService } from "@/services/auth";
import { useWorkspaceStore } from "@/stores/workspace";

const workspace = useWorkspaceStore();
const email = ref("");
const touched = ref(false);
const sent = ref(false);
const emailError = computed(() => (touched.value && !email.value.trim() ? "Enter your email." : null));

const { execute: request, loading, error } = useApiCall((e: string) => authService.forgotPassword(e));

async function submit() {
  touched.value = true;
  if (emailError.value || loading.value) return;
  await request(email.value.trim());
  if (!error.value) sent.value = true;
}

const fieldError = computed(() => error.value?.fieldErrors.email?.[0] ?? null);
const formError = computed(() => (error.value && !fieldError.value ? error.value.message : null));
</script>

<template>
  <AuthCard title="Forgot your password?" :subtitle="workspace.signInMethod === 'Password' ? 'We\'ll email you a link to choose a new one.' : undefined">
    <SignInMethodGate>
      <template #password>
        <div v-if="sent" class="flex flex-col gap-5" data-testid="forgot-sent">
          <span class="flex size-12 items-center justify-center rounded-2xl bg-highlight text-highlight-foreground">
            <MailCheck class="size-6" aria-hidden="true" />
          </span>
          <p class="text-sm text-muted-foreground">
            If {{ email.trim() }} has an account, a link is on its way. It works for one hour.
          </p>
          <Button variant="outline" size="lg" as-child class="w-full"><RouterLink to="/login">Back to sign in</RouterLink></Button>
        </div>

        <form v-else class="flex flex-col gap-4" novalidate @submit.prevent="submit">
          <p
            v-if="formError"
            role="alert"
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
              :aria-invalid="!!(emailError || fieldError)"
            />
            <p v-if="emailError || fieldError" class="text-xs text-destructive">
              {{ emailError ?? fieldError }}
            </p>
          </div>
          <Button type="submit" variant="highlight" size="lg" class="mt-2 w-full" :disabled="loading" data-testid="forgot-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            Send link
          </Button>
          <RouterLink to="/login" class="self-center text-sm text-muted-foreground hover:text-foreground hover:underline">
            Back to sign in
          </RouterLink>
        </form>
      </template>
    </SignInMethodGate>
  </AuthCard>
</template>
