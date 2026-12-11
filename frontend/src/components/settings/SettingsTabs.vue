<script setup lang="ts">
import { computed } from "vue";
import { useAuthStore } from "@/stores/auth";
import type { WorkspacePermission } from "@/services/auth";

const auth = useAuthStore();
const all: { to: string; label: string; needs?: WorkspacePermission }[] = [
  { to: "/settings", label: "General", needs: "WorkspaceManageSettings" },
  { to: "/settings/users", label: "Users", needs: "WorkspaceManageUsers" },
  { to: "/settings/notifications", label: "Notifications" },
];
const tabs = computed(() => all.filter((t) => !t.needs || auth.can(t.needs)));
</script>

<template>
  <!-- Members have one settings page: no tabs for it. -->
  <nav v-if="tabs.length > 1" class="flex gap-1 border-b" aria-label="Settings sections" data-testid="settings-tabs">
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
