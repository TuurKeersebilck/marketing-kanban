<script setup lang="ts">
import { computed } from "vue";
import AuthCard from "@/components/auth/AuthCard.vue";
import SignInMethodGate from "@/components/auth/SignInMethodGate.vue";
import GoogleButton from "@/components/auth/GoogleButton.vue";
import { Button } from "@/components/ui/button";
import { useGoogleError } from "@/composables/useGoogleError";
import { useLinkToken } from "@/composables/useLinkToken";

/** Where the link from ConnectLinkView's email lands (#200). */
const refused = useGoogleError();
const token = useLinkToken();
const invalid = computed(() => !token || refused?.code === "CONNECT_LINK_INVALID");
</script>

<template>
  <AuthCard title="Connect your account">
    <SignInMethodGate>
      <template #google>
        <div v-if="invalid" class="flex flex-col gap-5" data-testid="connect-invalid">
          <p class="text-sm text-muted-foreground">This link is incomplete, was already used or has expired.</p>
          <Button variant="outline" size="lg" as-child><RouterLink to="/connect-link">Ask for a new link</RouterLink></Button>
        </div>
        <div v-else class="flex flex-col gap-5">
          <p class="text-sm text-muted-foreground">
            Choose the Google account with the email address this link was sent to. From then on you sign in with that account.
            You are signed out on your other devices, and connected AI assistants are disconnected.
          </p>
          <GoogleButton :start="{ flow: 'Connect', token }" :refused="refused" />
          <RouterLink to="/connect-link" class="self-center text-sm text-muted-foreground hover:text-foreground hover:underline">
            Ask for a new link
          </RouterLink>
        </div>
      </template>
    </SignInMethodGate>
  </AuthCard>
</template>
