<script setup lang="ts">
import { useAuthStore } from "@/stores/auth";

const auth = useAuthStore();
const tabs = [
  { to: "/settings", label: "General" },
  { to: "/settings/users", label: "Users" },
];
</script>

<template>
  <!-- Only admins have more than one settings page. -->
  <nav v-if="auth.can('WorkspaceManageUsers')" class="flex gap-1 border-b" aria-label="Settings sections" data-testid="settings-tabs">
    <RouterLink
      v-for="tab in tabs"
      :key="tab.to"
      :to="tab.to"
      class="-mb-px border-b-2 border-transparent px-3 py-2 text-sm text-muted-foreground hover:text-foreground"
      exact-active-class="!border-primary font-medium !text-foreground"
    >
      {{ tab.label }}
    </RouterLink>
  </nav>
</template>
