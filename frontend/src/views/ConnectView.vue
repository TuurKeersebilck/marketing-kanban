<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { useRoute } from "vue-router";
import { Loader2 } from "@lucide/vue";
import AuthCard from "@/components/auth/AuthCard.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { Button } from "@/components/ui/button";
import { useApiCall } from "@/composables/useApiCall";
import { browser } from "@/lib/browser";
import { mcpService, type Consent, type ConnectRequest } from "@/services/mcp";
import { useAuthStore } from "@/stores/auth";

/**
 * An AI assistant asks for access (#156). The name it shows is only its own claim, so the page puts the address
 * the access goes to next to it. The server checks the request before anything is shown or sent.
 */
const auth = useAuthStore();
const route = useRoute();
const param = (name: string) => (typeof route.query[name] === "string" ? (route.query[name] as string) : undefined);
const request: ConnectRequest = {
  responseType: param("response_type"),
  clientId: param("client_id"),
  redirectUri: param("redirect_uri"),
  codeChallenge: param("code_challenge"),
  codeChallengeMethod: param("code_challenge_method"),
  state: param("state"),
  resource: param("resource"),
};

const consent = ref<Consent | null>(null);
/** The one thing here the asker can't make up, so it is the title; the name is only quoted. */
const where = computed(() => consent.value?.redirectHost ?? "");
const canWrite = ref(false);
const done = ref(false);
const { execute: load, error: loadError } = useApiCall(() => mcpService.consent(request));
const { execute: decide, loading: deciding, error: decideError } = useApiCall((approve: boolean) =>
  mcpService.decide(request, approve, canWrite.value),
);

onMounted(async () => {
  consent.value = (await load()) ?? null;
});

async function answer(approve: boolean) {
  if (deciding.value || done.value) return;
  const target = await decide(approve);
  if (!target) return;
  done.value = true; // the browser is leaving; a second click would ask for a second connection
  browser.assign(target);
}
</script>

<template>
  <AuthCard
    :title="consent ? `Give ${where} access?` : 'Connect an AI assistant'"
    :subtitle="auth.user ? `You are signed in as ${auth.user.displayName} (${auth.user.email}).` : undefined"
  >
    <div v-if="loadError" class="flex flex-col gap-4" data-testid="connect-error">
      <p role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive">{{ loadError.message }}</p>
      <Button as-child variant="outline" class="self-start"><RouterLink to="/">Go to the app</RouterLink></Button>
    </div>
    <LoadingState v-else-if="!consent" :rows="3" label="Checking the request" />

    <form v-else class="flex flex-col gap-6" data-testid="connect" @submit.prevent="answer(true)">
      <div class="rounded-lg border bg-muted/50 p-4 text-sm">
        <p class="text-muted-foreground">Access goes to</p>
        <p class="mt-0.5 font-mono font-medium break-all" data-testid="connect-host">{{ where }}</p>
        <p class="mt-2 break-words text-muted-foreground" data-testid="connect-name">
          It calls itself "{{ consent.clientName }}", but anyone can use any name.
          <template v-if="consent.isThisComputer">This address is a program on the computer you are using now, such as Claude Code. Only continue if you just started it yourself.</template>
          <template v-else>Check the address: Claude's is claude.ai or claude.com. Only continue if you just started this yourself.</template>
        </p>
      </div>

      <fieldset class="flex flex-col gap-2">
        <legend class="mb-2 text-sm font-medium">What may it do, as you?</legend>
        <label class="flex cursor-pointer gap-3 rounded-lg border p-3 has-checked:border-ring has-checked:bg-accent/40">
          <input v-model="canWrite" type="radio" name="access" :value="false" class="mt-1 self-start accent-primary" data-testid="connect-read" />
          <span class="text-sm"><span class="block font-medium">Only read</span><span class="text-muted-foreground">Boards, tickets and comments you can see.</span></span>
        </label>
        <label class="flex cursor-pointer gap-3 rounded-lg border p-3 has-checked:border-ring has-checked:bg-accent/40">
          <input v-model="canWrite" type="radio" name="access" :value="true" class="mt-1 self-start accent-primary" data-testid="connect-write" />
          <span class="text-sm"><span class="block font-medium">Read and make changes</span><span class="text-muted-foreground">Also create, edit, move, assign and archive tickets, comment, and send feedback about the app to your Workspace Admins. It can't delete anything.</span></span>
        </label>
      </fieldset>

      <ul class="list-disc space-y-1.5 pl-4 text-sm text-muted-foreground">
        <li>What it reads goes to the company behind the assistant.</li>
        <li>Text in a ticket can try to mislead an assistant. Check what it wants to change before you allow it.</li>
        <li>You can disconnect it at any time under Settings, AI assistants.</li>
      </ul>

      <p v-if="decideError" role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive">{{ decideError.message }}</p>
      <p v-if="done" role="status" class="text-sm text-muted-foreground" data-testid="connect-done">Going back to {{ where }}. You can close this page if nothing happens.</p>
      <div v-else class="flex flex-wrap gap-2">
        <Button type="submit" :disabled="deciding" data-testid="connect-approve"><Loader2 v-if="deciding" class="size-4 animate-spin" /> Connect</Button>
        <Button type="button" variant="outline" :disabled="deciding" data-testid="connect-deny" @click="answer(false)">Cancel</Button>
      </div>
    </form>
  </AuthCard>
</template>
