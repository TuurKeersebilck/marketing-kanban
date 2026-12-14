<script setup lang="ts">
import { LABEL_CHIP_CLASSES, LABEL_SWATCH_CLASSES, type Label } from "@/services/labels";

defineProps<{ labels: Label[] }>();
</script>

<template>
  <span v-if="labels.length" class="flex flex-wrap gap-1" data-testid="label-chips">
    <!-- A soft tint plus a dot of the full colour: the dot keeps colours apart where the tints get close. -->
    <span
      v-for="label in labels"
      :key="label.id"
      :class="['inline-flex max-w-full min-w-0 items-center gap-1 rounded-full py-0.5 pr-2 pl-1.5 text-[11px] leading-4 font-medium', LABEL_CHIP_CLASSES[label.color]]"
    >
      <span :class="['size-1.5 shrink-0 rounded-full', LABEL_SWATCH_CLASSES[label.color]]" aria-hidden="true" />
      <span class="truncate">{{ label.name }}</span>
    </span>
  </span>
</template>
