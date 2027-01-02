<script setup lang="ts" generic="T extends string">
import type { Component } from "vue";

/** A choice between a few views: the chosen one is a raised card on a sunken track. */
defineProps<{
  options: readonly { value: T; label: string; icon?: Component }[];
  modelValue: T;
  label: string;
  /** Each button's test id is this and its value. */
  testid: string;
  /** Where there is no room for the words (always, or below the xl width): only icons. A screen reader still reads them. */
  iconOnly?: boolean | "max-xl";
}>();
const emit = defineEmits<{ "update:modelValue": [value: T] }>();
</script>

<template>
  <div class="flex shrink-0 rounded-lg bg-foreground/5 p-0.5 text-xs dark:bg-white/6" role="group" :aria-label="label">
    <button
      v-for="option in options"
      :key="option.value"
      type="button"
      :class="[
        'flex h-7 items-center gap-1.5 rounded-md px-2.5 font-medium transition-colors focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none',
        modelValue === option.value ? 'bg-card text-foreground shadow-card dark:bg-accent' : 'text-muted-foreground hover:text-foreground',
      ]"
      :aria-pressed="modelValue === option.value"
      :title="iconOnly ? option.label : undefined"
      :data-testid="`${testid}-${option.value}`"
      @click="emit('update:modelValue', option.value)"
    >
      <component :is="option.icon" v-if="option.icon" class="size-3.5" aria-hidden="true" />
      <span :class="iconOnly === 'max-xl' ? 'max-xl:sr-only' : iconOnly && 'sr-only'">{{ option.label }}</span>
    </button>
  </div>
</template>
