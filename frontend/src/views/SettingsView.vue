<script setup lang="ts">
import { Loader2, Mail, Settings } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import SettingsTabs from "@/components/settings/SettingsTabs.vue";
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
  <div class="mx-auto flex w-full max-w-3xl flex-col gap-6 p-4 sm:p-6">
    <SettingsTabs />
    <WorkspaceSettingsSection v-if="auth.can('WorkspaceManageSettings')" />
    <section
      v-if="auth.can('WorkspaceManageSettings')"
      class="rounded-xl border bg-card p-5"
      data-testid="email-settings"
    >
      <div class="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
        <div class="flex items-start gap-3">
          <div class="rounded-md bg-muted p-2"><Mail class="size-4" /></div>
          <div>
            <h2 class="font-medium">Email</h2>
            <p class="text-sm text-muted-foreground">
              Sent through the SMTP server set on the server. Send yourself a test to check it works.
            </p>
          </div>
        </div>
        <Button variant="outline" :disabled="sending" data-testid="send-test-email" @click="sendTestEmail">
          <Loader2 v-if="sending" class="size-4 animate-spin" />
          Send test email
        </Button>
      </div>
    </section>

    <EmptyState v-else :icon="Settings" title="Settings" description="Workspace and profile settings will live here." />
  </div>
</template>
