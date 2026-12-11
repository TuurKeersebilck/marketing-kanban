<script setup lang="ts">
import { LABEL_CHIP_CLASSES, type Label } from "@/services/labels";

defineProps<{ labels: Label[] }>();
</script>

<template>
  <span v-if="labels.length" class="flex flex-wrap gap-1" data-testid="label-chips">
    <span
      v-for="label in labels"
      :key="label.id"
      :class="['max-w-full truncate rounded px-1.5 py-0.5 text-[11px] leading-none font-medium', LABEL_CHIP_CLASSES[label.color]]"
    >{{ label.name }}</span>
  </span>
</template>
