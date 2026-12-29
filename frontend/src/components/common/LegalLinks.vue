<script setup lang="ts">
import { computed } from "vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { LEGAL_TITLES } from "@/services/legal";

/**
 * Links to the privacy notice and the terms (#239), only the ones there are. In a new tab: an invitation or password page
 * has taken its token out of the address, so leaving it would lose the link.
 */
const workspace = useWorkspaceStore();
const kinds = computed(() => [...(workspace.hasPrivacyNotice ? ["privacy" as const] : []), ...(workspace.hasTerms ? ["terms" as const] : [])]);
</script>

<template>
  <nav v-if="kinds.length" aria-label="Privacy and terms" class="flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted-foreground" data-testid="legal-links">
    <a v-for="kind in kinds" :key="kind" :href="`/${kind}`" target="_blank" rel="noopener" class="hover:text-foreground hover:underline">
      {{ LEGAL_TITLES[kind] }}<span class="sr-only"> (opens in a new tab)</span>
    </a>
  </nav>
</template>
