<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { useApiCall } from "@/composables/useApiCall";
import type { GoogleError } from "@/composables/useGoogleError";
import { authService, type GoogleStart } from "@/services/auth";
import { browser } from "@/router/guards";

/** "Continue with Google" (#200), with what went wrong the previous time above it. */
const props = defineProps<{
  start: GoogleStart;
  /** Why the last trip was refused, from the address (useGoogleError). */
  refused?: GoogleError | null;
  /** The address an emailed link is for, to say which account to choose. */
  expectedEmail?: string;
}>();

const { execute: startGoogle, loading, error } = useApiCall((start: GoogleStart) => authService.startGoogle(start));
/** Stays on until the browser has left for Google, so a second click can't start a second trip. */
const leaving = ref(false);

/** After a refusal Google must ask which account: with one signed in, it would silently send back the same one. */
const WRONG_ACCOUNT = ["GOOGLE_NO_ACCESS", "GOOGLE_NOT_CONNECTED", "INVITE_LINK_NEEDED", "GOOGLE_ACCOUNT_MISMATCH", "GOOGLE_ACCOUNT_IN_USE"];
const chooseAnother = computed(() => WRONG_ACCOUNT.includes(props.refused?.code ?? ""));
const message = computed(() => {
  if (error.value) return error.value.message;
  if (props.refused?.code === "GOOGLE_ACCOUNT_MISMATCH" && props.expectedEmail) return `This link is for ${props.expectedEmail}. Choose the Google account with that address.`;
  return props.refused?.message ?? null;
});

/** useLinkToken took the link's token out of the address. Back from Google may load the page afresh, which needs it there. */
function showToken(on: boolean) {
  if (!props.start.token) return;
  window.history.replaceState(window.history.state, "", window.location.pathname + (on ? `#${props.start.token}` : ""));
}

async function go() {
  if (loading.value || leaving.value) return;
  const url = await startGoogle({ ...props.start, chooseAccount: chooseAnother.value });
  if (!url) return;
  leaving.value = true;
  showToken(true);
  browser.assign(url);
}

// Back from Google with the Back button: the browser may show this page as it was left, still waiting.
const onPageShow = (event: PageTransitionEvent) => {
  if (!event.persisted) return;
  leaving.value = false;
  showToken(false);
};
onMounted(() => window.addEventListener("pageshow", onPageShow));
onBeforeUnmount(() => window.removeEventListener("pageshow", onPageShow));
</script>

<template>
  <div class="flex flex-col gap-4">
    <p
      v-if="message"
      role="alert"
      data-testid="google-error"
      class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive"
    >
      {{ message }}
    </p>
    <Button type="button" variant="outline" size="lg" class="w-full bg-card" :disabled="loading || leaving" data-testid="google-button" @click="go">
      <Loader2 v-if="loading || leaving" class="size-4 animate-spin" />
      <!-- Google's own mark, in its own colours, as its branding rules ask. -->
      <svg v-else viewBox="0 0 48 48" class="size-4.5" aria-hidden="true">
        <path fill="#EA4335" d="M24 9.5c3.54 0 6.71 1.22 9.21 3.6l6.85-6.85C35.9 2.38 30.47 0 24 0 14.62 0 6.51 5.38 2.56 13.22l7.98 6.19C12.43 13.72 17.74 9.5 24 9.5z" />
        <path fill="#4285F4" d="M46.98 24.55c0-1.57-.15-3.09-.38-4.55H24v9.02h12.94c-.58 2.96-2.26 5.48-4.78 7.18l7.73 6c4.51-4.18 7.09-10.36 7.09-17.65z" />
        <path fill="#FBBC05" d="M10.53 28.59c-.48-1.45-.76-2.99-.76-4.59s.27-3.14.76-4.59l-7.98-6.19C.92 16.46 0 20.12 0 24c0 3.88.92 7.54 2.56 10.78l7.97-6.19z" />
        <path fill="#34A853" d="M24 48c6.48 0 11.93-2.13 15.89-5.81l-7.73-6c-2.15 1.45-4.92 2.3-8.16 2.3-6.26 0-11.57-4.22-13.47-9.91l-7.98 6.19C6.51 42.62 14.62 48 24 48z" />
      </svg>
      {{ chooseAnother ? "Choose another Google account" : "Continue with Google" }}
    </Button>
  </div>
</template>
