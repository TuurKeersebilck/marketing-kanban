<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { Loader2 } from "@lucide/vue";
import AuthCard from "@/components/auth/AuthCard.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import PasswordInput from "@/components/auth/PasswordInput.vue";
import { useApiCall } from "@/composables/useApiCall";
import { useLinkToken } from "@/composables/useLinkToken";
import { inviteService } from "@/services/invites";
import { browser } from "@/router/guards";
import SignInGate from "@/components/auth/SignInGate.vue";
import OrDivider from "@/components/auth/OrDivider.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import GoogleButton from "@/components/auth/GoogleButton.vue";
import { useGoogleError } from "@/composables/useGoogleError";

const workspace = useWorkspaceStore();
// Before the token: reading that takes the query off the address too.
const googleError = useGoogleError();
const token = useLinkToken();

const { execute: lookup, loading: looking, error: lookupError } = useApiCall((t: string) => inviteService.lookup(t));
const details = ref<Awaited<ReturnType<typeof inviteService.lookup>> | null>(null);
// True until the lookup has answered, so the first render shows loading, not "invalid link".
const checking = ref(!!token);
onMounted(async () => {
  if (token) details.value = (await lookup(token)) ?? null;
  checking.value = false;
});

const name = ref("");
const password = ref("");
const confirm = ref("");
const touched = ref(false);

const nameError = computed(() => (touched.value && !name.value.trim() ? "Enter your name." : null));
const passwordError = computed(() =>
  touched.value && password.value.length < 10 ? "Use at least 10 characters." : null,
);
const confirmError = computed(() =>
  touched.value && confirm.value !== password.value ? "The passwords don't match." : null,
);

const {
  execute: accept,
  loading: accepting,
  error,
} = useApiCall((n: string, p: string) => inviteService.accept(token, n, p));

async function submit() {
  touched.value = true;
  if (nameError.value || passwordError.value || confirmError.value || accepting.value) return;
  // A full page load: the app starts fresh as the new user.
  if (await accept(name.value.trim(), password.value)) browser.assign("/");
}

const fieldError = (field: string) => error.value?.fieldErrors[field]?.[0] ?? null;
const formError = computed(() =>
  error.value && Object.keys(error.value.fieldErrors).length === 0 ? error.value.message : null,
);
/** What accepting gives, as the inviter set it (#190). */
const gives = computed(() => {
  if (!details.value) return "";
  if (details.value.workspaceRole === "Admin") return "You'll be a workspace admin, with access to every board.";
  return details.value.boards.length ? `You'll get access to ${details.value.boards.join(", ")}.` : "";
});
</script>

<template>
  <AuthCard title="Join your team" :subtitle="details ? `${details.email}` : undefined">
    <LoadingState v-if="checking || looking" />

    <div
      v-else-if="!token || lookupError || !details"
      class="flex flex-col gap-5"
      data-testid="invite-invalid"
    >
      <p class="text-sm text-muted-foreground">
        {{ lookupError?.message ?? "This invitation link is incomplete. Open it again from the email." }}
      </p>
      <Button variant="outline" size="lg" as-child><RouterLink to="/login">Go to sign in</RouterLink></Button>
    </div>

    <SignInGate v-else>
      <div class="flex flex-col gap-5">
        <p class="-mt-4 text-sm text-muted-foreground" data-testid="invite-boards">
          {{ gives }}
          {{ workspace.googleSignIn ? `Use the Google account of ${details.email}, or choose a name and password.` : "Choose your name and a password to get started." }}
        </p>
        <template v-if="workspace.googleSignIn">
          <GoogleButton :start="{ flow: 'Invite', token }" :refused="googleError" :expected-email="details.email" />
          <OrDivider>or with a password</OrDivider>
        </template>

        <form class="flex flex-col gap-4" novalidate @submit.prevent="submit">
          <p
            v-if="formError"
            role="alert"
            class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive"
          >
            {{ formError }}
          </p>

          <div class="flex flex-col gap-1.5">
            <label for="name" class="text-sm font-medium">Your name</label>
            <Input
              id="name"
              v-model="name"
              autocomplete="name"
              autofocus
              :aria-invalid="!!(nameError || fieldError('displayName'))"
            />
            <p v-if="nameError || fieldError('displayName')" class="text-xs text-destructive">
              {{ nameError ?? fieldError("displayName") }}
            </p>
          </div>

          <div class="flex flex-col gap-1.5">
            <label for="password" class="text-sm font-medium">Password</label>
            <PasswordInput
              id="password"
              v-model="password"
              autocomplete="new-password"
              :aria-invalid="!!(passwordError || fieldError('password'))"
            />
            <p v-if="passwordError || fieldError('password')" class="text-xs text-destructive">
              {{ passwordError ?? fieldError("password") }}
            </p>
            <p v-else class="text-xs text-muted-foreground">At least 10 characters. A short sentence works well.</p>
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

          <Button type="submit" variant="highlight" size="lg" class="mt-2 w-full" :disabled="accepting" data-testid="accept-submit">
            <Loader2 v-if="accepting" class="size-4 animate-spin" />
            Create account
          </Button>
        </form>
      </div>
    </SignInGate>
  </AuthCard>
</template>
