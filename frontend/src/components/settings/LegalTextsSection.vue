<script setup lang="ts">
import { onMounted, ref } from "vue";
import SettingsSection from "./SettingsSection.vue";
import LegalTextDialog from "./LegalTextDialog.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { Button } from "@/components/ui/button";
import { useApiCall } from "@/composables/useApiCall";
import { LEGAL_TITLES, legalService, type LegalKind, type LegalText } from "@/services/legal";
import { useWorkspaceStore } from "@/stores/workspace";

/** Settings → Workspace → General: the privacy notice and the terms of use (#239). */
const KINDS: LegalKind[] = ["privacy", "terms"];
const workspace = useWorkspaceStore();

const texts = ref<LegalText[] | null>(null);
const { execute: fetchTexts, error } = useApiCall(() => legalService.all());

function apply(result: LegalText[]) {
  texts.value = result;
  workspace.setLegal(!!textOf("privacy"), !!textOf("terms")); // the links elsewhere follow at once
}
async function load() {
  const result = await fetchTexts();
  if (result) apply(result);
}
onMounted(load);

const textOf = (kind: LegalKind) => texts.value?.find((t) => t.kind.toLowerCase() === kind) ?? null;
const date = (iso: string) => new Date(iso).toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" });

const editing = ref<LegalKind>("privacy");
const dialogOpen = ref(false);
function edit(kind: LegalKind) {
  editing.value = kind;
  dialogOpen.value = true;
}
</script>

<template>
  <SettingsSection title="Privacy and terms" data-testid="legal-settings">
    <template #description>
      <p>Tell people how you handle their data, and what you expect of them. Each text gets a page of its own, linked from the sign-in and invitation pages, the invitation email and everyone's profile menu.</p>
      <p class="mt-2">What to write is up to your organisation. The project's documentation has an example to fill in, with what the app keeps and for how long: <span class="font-mono text-xs">docs/privacy-notice.md</span>.</p>
    </template>

    <LoadingState v-if="!texts && !error" :rows="2" label="Loading the texts" />
    <ErrorState v-else-if="!texts && error" :message="error.message" @retry="load" />
    <ul v-else class="-my-2 divide-y">
      <li v-for="kind in KINDS" :key="kind" class="flex flex-wrap items-center gap-x-4 gap-y-2 py-4" :data-testid="`legal-row-${kind}`">
        <div class="min-w-0 flex-1">
          <p class="text-sm font-medium">{{ LEGAL_TITLES[kind] }}</p>
          <p class="mt-0.5 text-xs text-muted-foreground">
            <template v-if="textOf(kind)">Public, last changed on {{ date(textOf(kind)!.changedAt) }}</template>
            <template v-else>None yet: nobody sees anything about it</template>
          </p>
        </div>
        <Button v-if="textOf(kind)" as-child variant="ghost" size="sm">
          <a :href="`/${kind}`" target="_blank" rel="noopener">View<span class="sr-only"> the {{ LEGAL_TITLES[kind].toLowerCase() }} (opens in a new tab)</span></a>
        </Button>
        <Button variant="outline" size="sm" :data-testid="`legal-edit-${kind}`" @click="edit(kind)">
          {{ textOf(kind) ? "Edit" : "Add" }}<span class="sr-only"> the {{ LEGAL_TITLES[kind].toLowerCase() }}</span>
        </Button>
      </li>
    </ul>
    <LegalTextDialog v-model:open="dialogOpen" :kind="editing" :text="textOf(editing)" @saved="apply" />
  </SettingsSection>
</template>
