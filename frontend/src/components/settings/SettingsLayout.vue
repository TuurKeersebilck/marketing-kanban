<script setup lang="ts">
import SettingsTabs from "./SettingsTabs.vue";

/**
 * The frame of the workspace settings pages (General, Users, Account, Notifications): the page title
 * in display type, the tabs, then the sections, separated by a hairline instead of each in its own box.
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
    <SettingsTabs class="mt-6" />
    <div class="mt-6 flex flex-col divide-y sm:mt-8">
      <slot />
    </div>
  </div>
</template>
