<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { FileText } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import WorkspaceLogo from "@/components/layout/WorkspaceLogo.vue";
import { useApiCall } from "@/composables/useApiCall";
import { LEGAL_TITLES, legalService, type LegalKind, type LegalText } from "@/services/legal";
import { useAuthStore } from "@/stores/auth";
import { useWorkspaceStore } from "@/stores/workspace";

/** The privacy notice or the terms (#239), for anyone, with or without an account. */
const props = defineProps<{ kind: LegalKind }>();
const workspace = useWorkspaceStore();
const auth = useAuthStore();

const text = ref<LegalText | null>(null);
const { execute: fetchText, error } = useApiCall((kind: LegalKind) => legalService.get(kind));

async function load() {
  const kind = props.kind;
  text.value = null;
  const result = await fetchText(kind);
  if (result && kind === props.kind) text.value = result;
}
watch(() => props.kind, load, { immediate: true });

const title = computed(() => LEGAL_TITLES[props.kind]);
const isMissing = computed(() => error.value?.code === "LEGAL_TEXT_NOT_FOUND");
const changedOn = computed(() =>
  text.value && new Date(text.value.changedAt).toLocaleDateString(undefined, { day: "numeric", month: "long", year: "numeric" }),
);
</script>

<template>
  <div class="flex min-h-svh flex-col bg-background">
    <header class="border-b">
      <div class="mx-auto flex w-full max-w-[74ch] items-center justify-between gap-4 px-5 py-4">
        <div class="flex min-w-0 items-center gap-3">
          <WorkspaceLogo :name="workspace.name" :logo-url="workspace.logoUrl" />
          <span class="truncate font-display text-[0.9375rem] font-bold tracking-tight">{{ workspace.name }}</span>
        </div>
        <RouterLink to="/" class="shrink-0 text-sm text-muted-foreground hover:text-foreground hover:underline" data-testid="legal-home">
          {{ auth.isSignedIn ? "To the app" : "Sign in" }}
        </RouterLink>
      </div>
    </header>

    <main class="mx-auto flex w-full max-w-[74ch] flex-1 flex-col px-5 py-10">
      <EmptyState v-if="isMissing" :icon="FileText" :title="`No ${title.toLowerCase()} here`" :description="`${workspace.name} hasn't published anything here.`" />
      <ErrorState v-else-if="error" :message="error.message" @retry="load" />
      <LoadingState v-else-if="!text" :rows="6" :label="`Loading the ${title.toLowerCase()}`" />
      <template v-else>
        <h1 class="page-title" data-testid="legal-title">{{ title }}</h1>
        <p class="mt-2 text-sm text-muted-foreground" data-testid="legal-changed">Last changed on {{ changedOn }}</p>
        <div class="mt-6 mb-8 h-px bg-border" />
        <!-- Cleaned by the server before it was stored (security#Rich text). -->
        <article class="rich-text legal-page" data-testid="legal-body" v-html="text.body" />
      </template>
    </main>
  </div>
</template>
