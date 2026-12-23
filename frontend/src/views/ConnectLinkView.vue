<script setup lang="ts">
import { computed, ref } from "vue";
import { Loader2, MailCheck } from "@lucide/vue";
import AuthCard from "@/components/auth/AuthCard.vue";
import SignInMethodGate from "@/components/auth/SignInMethodGate.vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { useApiCall } from "@/composables/useApiCall";
import { authService } from "@/services/auth";

/** With Google sign-in (#200): asks for the link that connects a Google account to an existing account. */
const email = ref("");
const touched = ref(false);
const sent = ref(false);

const { execute: request, loading, error } = useApiCall((e: string) => authService.connectLink(e));
const emailError = computed(() => (touched.value && !email.value.trim() ? "Enter your email." : null) ?? error.value?.fieldErrors.email?.[0] ?? null);
const formError = computed(() => (error.value && !error.value.fieldErrors.email ? error.value.message : null));

async function submit() {
  touched.value = true;
  error.value = null;
  if (emailError.value || loading.value) return;
  await request(email.value.trim());
  if (!error.value) sent.value = true;
}
</script>

<template>
  <AuthCard title="Connect your account" subtitle="For an account you already have here. We'll email you a link to connect your Google account.">
    <SignInMethodGate>
      <template #google>
        <div v-if="sent" class="flex flex-col gap-5" data-testid="connect-sent">
          <span class="flex size-12 items-center justify-center rounded-2xl bg-highlight text-highlight-foreground">
            <MailCheck class="size-6" aria-hidden="true" />
          </span>
          <p class="text-sm text-muted-foreground">
            If {{ email.trim() }} has an account, a link is on its way. It works for one hour.
          </p>
          <Button variant="outline" size="lg" as-child class="w-full"><RouterLink to="/login">Back to sign in</RouterLink></Button>
        </div>

        <form v-else class="flex flex-col gap-4" novalidate @submit.prevent="submit">
          <p v-if="formError" role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive">
            {{ formError }}
          </p>
          <div class="flex flex-col gap-1.5">
            <label for="email" class="text-sm font-medium">Email</label>
            <Input id="email" v-model="email" type="email" autocomplete="username" autofocus :aria-invalid="!!emailError" aria-describedby="email-error" />
            <p v-if="emailError" id="email-error" class="text-xs text-destructive">{{ emailError }}</p>
          </div>
          <Button type="submit" variant="highlight" size="lg" class="mt-2 w-full" :disabled="loading" data-testid="connect-submit">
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
