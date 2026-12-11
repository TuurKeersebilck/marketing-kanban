<script setup lang="ts">
import type { HelpTopic } from "./topics";

/** A link to another help page: the topic is checked against the list when the app is built. */
defineProps<{ to: HelpTopic }>();
</script>

<template>
  <RouterLink :to="`/help/${to}`" :data-help-link="to"><slot /></RouterLink>
</template>
