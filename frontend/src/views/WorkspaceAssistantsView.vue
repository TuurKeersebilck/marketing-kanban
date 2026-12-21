<script setup lang="ts">
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import McpSettingsSection from "@/components/settings/McpSettingsSection.vue";
import McpWorkspaceConnectionsSection from "@/components/settings/McpWorkspaceConnectionsSection.vue";
import { useAuthStore } from "@/stores/auth";

/** Settings → Workspace → AI assistants (#156, #164): the switch, and whose assistants are connected. */
const auth = useAuthStore();
</script>

<template>
  <SettingsLayout>
    <McpSettingsSection v-if="auth.can('WorkspaceManageSettings')" />
    <McpWorkspaceConnectionsSection v-if="auth.can('WorkspaceManageUsers')" />
  </SettingsLayout>
</template>
