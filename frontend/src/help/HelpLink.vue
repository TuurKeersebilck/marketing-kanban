<script setup lang="ts">
import type { HelpTopic } from "./topics";

/** A link to another help page: the topic is checked against the list when the app is built. */
defineProps<{
  to: HelpTopic;
  /** The heading to open it at, as in the address of the page. */
  section?: string;
}>();
</script>

<template>
  <RouterLink :to="{ path: `/help/${to}`, hash: section && `#${section}` }" :data-help-link="to"><slot /></RouterLink>
</template>
