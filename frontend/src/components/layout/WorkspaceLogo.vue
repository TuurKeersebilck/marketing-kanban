<script setup lang="ts">
import { computed } from "vue";

const props = defineProps<{ name: string; logoUrl: string | null }>();

const initials = computed(() =>
  props.name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((word) => word[0]?.toUpperCase() ?? "")
    .join(""),
);
</script>

<template>
  <img v-if="logoUrl" :src="logoUrl" :alt="`${name} logo`" class="size-8 shrink-0 rounded-md object-contain" />
  <div
    v-else
    class="bg-primary text-primary-foreground flex size-8 shrink-0 items-center justify-center rounded-md text-xs font-semibold"
    aria-hidden="true"
  >
    {{ initials }}
  </div>
</template>
