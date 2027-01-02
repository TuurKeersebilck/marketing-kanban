<script setup lang="ts">
import { computed } from "vue";
import { textWithLinks } from "@/lib/textLinks";

/** The line under a board's title (#291): plain text, with its addresses as links. */
const props = defineProps<{ text: string }>();
const parts = computed(() => textWithLinks(props.text));
</script>

<template>
  <!-- On one line in the source: a line break between two parts would show as a space. -->
  <p class="text-sm wrap-anywhere text-muted-foreground" data-testid="board-subtitle">
    <template v-for="(part, i) in parts" :key="i"><a v-if="part.href" :href="part.href" :title="part.href" target="_blank" rel="noopener noreferrer" class="rounded-sm text-foreground underline decoration-ring decoration-2 underline-offset-2 outline-none focus-visible:ring-3 focus-visible:ring-ring/80">{{ part.text }}</a><template v-else>{{ part.text }}</template></template>
  </p>
</template>
