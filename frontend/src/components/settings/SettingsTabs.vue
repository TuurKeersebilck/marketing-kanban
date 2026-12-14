<script setup lang="ts">
import { computed } from "vue";
import { useAuthStore } from "@/stores/auth";
import type { WorkspacePermission } from "@/services/auth";

const auth = useAuthStore();
const all: { to: string; label: string; needs?: WorkspacePermission }[] = [
  { to: "/settings", label: "General", needs: "WorkspaceManageSettings" },
  { to: "/settings/users", label: "Users", needs: "WorkspaceManageUsers" },
  { to: "/settings/account", label: "Account" },
  { to: "/settings/notifications", label: "Notifications" },
];
const tabs = computed(() => all.filter((t) => !t.needs || auth.can(t.needs)));
</script>

<template>
  <!-- Same tab style as the board's views: the active tab is bold, with the highlighter stroke under it.
       Scrolls sideways on a phone. The divider is an inset shadow so the stroke covers it in full. -->
  <nav
    v-if="tabs.length > 1"
    class="scrollbar-hidden -mx-4 flex items-end gap-5 overflow-x-auto overflow-y-hidden px-4 shadow-[inset_0_-1px_0_var(--color-border)] sm:mx-0 sm:px-0"
    aria-label="Settings sections"
    data-testid="settings-tabs"
  >
    <RouterLink
      v-for="tab in tabs"
      :key="tab.to"
      :to="tab.to"
      class="relative flex h-10 shrink-0 items-center text-sm font-medium text-muted-foreground transition-colors after:absolute after:inset-x-0 after:bottom-0 after:h-0.75 after:rounded-t-full after:transition-colors hover:text-foreground hover:after:bg-border focus-visible:outline-none focus-visible:after:!bg-ring"
      exact-active-class="!font-semibold !text-foreground after:!bg-highlight"
    >
      {{ tab.label }}
    </RouterLink>
  </nav>
</template>
