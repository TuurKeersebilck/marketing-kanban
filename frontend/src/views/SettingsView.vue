<script setup lang="ts">
import LegalTextsSection from "@/components/settings/LegalTextsSection.vue";
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import WorkspaceSettingsSection from "@/components/settings/WorkspaceSettingsSection.vue";

/** Settings → Workspace → General (#164): name, time zone and logo, and the privacy notice and terms (#239). The route lets only those who may change them in. */
</script>

<template>
  <SettingsLayout>
    <WorkspaceSettingsSection />
    <LegalTextsSection />
  </SettingsLayout>
</template>
