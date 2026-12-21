<script setup lang="ts">
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import WorkspaceSettingsSection from "@/components/settings/WorkspaceSettingsSection.vue";

/** Settings → Workspace → General (#164): name, time zone and logo. The route lets only those who may change them in. */
</script>

<template>
  <SettingsLayout>
    <WorkspaceSettingsSection />
  </SettingsLayout>
</template>
