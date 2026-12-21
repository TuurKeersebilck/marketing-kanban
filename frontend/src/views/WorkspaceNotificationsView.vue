<script setup lang="ts">
import { onMounted, ref } from "vue";
import { Loader2, Send } from "@lucide/vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
import { Button } from "@/components/ui/button";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { NOTIFICATION_GROUPS, notificationService, type NotificationEvent } from "@/services/notifications";
import { settingsService } from "@/services/settings";

/**
 * Settings → Workspace → Notifications (#164): what everyone gets until they choose for themselves, and a
 * test email to check the server's mail settings. The route lets only those who may change them in.
 */
const toast = useAppToast();

const defaults = ref<Record<string, boolean>>({});
const loading = ref(true);
const failed = ref<string | null>(null);

async function load() {
  loading.value = true;
  failed.value = null;
  try {
    defaults.value = Object.fromEntries((await notificationService.defaults()).map((d) => [d.event, d.enabled]));
  } catch (err) {
    failed.value = toApiError(err).message;
  } finally {
    loading.value = false;
  }
}
onMounted(load);

/**
 * Each row saves by itself. The answer has every default, also ones another admin just changed: take those
 * of rows not being saved here, and this row's only when it is its newest request.
 */
const latest: Record<string, number> = {};
const pending: Record<string, number> = {};

async function setDefault(event: NotificationEvent, value: unknown) {
  const enabled = value === "on";
  const previous = defaults.value[event]!;
  defaults.value[event] = enabled;
  const request = (latest[event] = (latest[event] ?? 0) + 1);
  pending[event] = (pending[event] ?? 0) + 1;
  try {
    const all = await notificationService.setDefault(event, enabled);
    pending[event]!--;
    for (const d of all) {
      if (d.event === event ? latest[d.event] !== request : (pending[d.event] ?? 0) > 0) continue;
      defaults.value[d.event] = d.enabled;
    }
  } catch (err) {
    pending[event]!--;
    toast.error(toApiError(err).message);
    if (latest[event] === request) defaults.value[event] = previous;
  }
}

const { execute: sendTest, loading: sending } = useApiCall(() => settingsService.sendTestEmail(), { errorToast: true });
async function sendTestEmail() {
  const result = await sendTest();
  if (result) toast.success(`Test email on its way to ${result.to}`);
}
</script>

<template>
  <SettingsLayout>
    <SettingsSection
      title="Defaults for everyone"
      description="Which notifications are emailed to people who haven't chosen for themselves. Everything also shows under the bell."
      flush
      data-testid="notification-defaults"
    >
      <LoadingState v-if="loading" class="p-5" label="Loading notification defaults" />
      <ErrorState v-else-if="failed" class="p-5" :message="failed" @retry="load" />
      <div v-for="g in NOTIFICATION_GROUPS" v-else :key="g.title" class="border-t first:border-t-0">
        <div class="bg-muted/50 px-5 py-3 sm:px-6">
          <h4 class="text-sm font-semibold">{{ g.title }}</h4>
          <p class="text-xs text-muted-foreground">{{ g.hint }}</p>
        </div>
        <ul class="divide-y">
          <li v-for="e in g.events" :key="e.event" class="flex flex-col gap-2 px-5 py-2.5 sm:flex-row sm:items-center sm:justify-between sm:gap-4 sm:px-6">
            <p class="text-sm font-medium">{{ e.label }}</p>
            <Select :model-value="defaults[e.event] ? 'on' : 'off'" @update:model-value="(v) => setDefault(e.event, v)">
              <SelectTrigger size="sm" class="w-full shrink-0 sm:w-36" :aria-label="`${e.label} default`" :data-testid="`default-${e.event}`">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="on">On</SelectItem>
                <SelectItem value="off">Off</SelectItem>
              </SelectContent>
            </Select>
          </li>
        </ul>
      </div>
    </SettingsSection>

    <SettingsSection title="Email" description="Sent through the SMTP server set on the server." data-testid="email-settings">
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
  </SettingsLayout>
</template>
