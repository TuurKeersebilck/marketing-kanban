<script setup lang="ts">
import { Loader2, Send } from "@lucide/vue";
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import McpSettingsSection from "@/components/settings/McpSettingsSection.vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
import WorkspaceSettingsSection from "@/components/settings/WorkspaceSettingsSection.vue";
import { Button } from "@/components/ui/button";
import { useAuthStore } from "@/stores/auth";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { settingsService } from "@/services/settings";

const auth = useAuthStore();
const toast = useAppToast();

const { execute: sendTest, loading: sending } = useApiCall(() => settingsService.sendTestEmail(), { errorToast: true });

async function sendTestEmail() {
  const result = await sendTest();
  if (result) toast.success(`Test email on its way to ${result.to}`);
}
</script>

<template>
  <SettingsLayout>
    <WorkspaceSettingsSection v-if="auth.can('WorkspaceManageSettings')" />
    <SettingsSection
      v-if="auth.can('WorkspaceManageSettings')"
      title="Email"
      description="Sent through the SMTP server set on the server."
      data-testid="email-settings"
    >
      <div class="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
        <div>
          <p class="text-sm font-medium">Test the connection</p>
          <p class="text-sm text-muted-foreground">Send yourself a test email to check it works.</p>
        </div>
        <Button variant="outline" class="shrink-0 self-start sm:self-auto" :disabled="sending" data-testid="send-test-email" @click="sendTestEmail">
          <Loader2 v-if="sending" class="size-4 animate-spin" />
          <Send v-else class="size-4" />
          Send test email
        </Button>
      </div>
    </SettingsSection>
    <McpSettingsSection v-if="auth.can('WorkspaceManageSettings')" />
  </SettingsLayout>
</template>
