<script setup lang="ts">
import SettingsNav from "./SettingsNav.vue";

/**
 * The frame of the settings pages (#164): the title, the menu (left on wide screens, a dropdown on a phone)
 * and the page's sections, separated by a hairline instead of each in its own box.
 */
withDefaults(defineProps<{ title?: string }>(), { title: "Settings" });
</script>

<template>
  <div class="page-container">
    <header class="flex flex-wrap items-end justify-between gap-4">
      <!-- h2: the layout's top bar has the page's h1. -->
      <h2 class="page-title">{{ title }}</h2>
      <slot name="actions" />
    </header>
    <div class="mt-6 grid gap-6 sm:mt-8 md:grid-cols-[11rem_minmax(0,1fr)] md:gap-10">
      <SettingsNav class="md:sticky md:top-6 md:self-start" />
      <!-- The sections put their heading beside the controls only when this column is wide enough. -->
      <div class="@container flex min-w-0 flex-col divide-y">
        <slot />
      </div>
    </div>
  </div>
</template>
