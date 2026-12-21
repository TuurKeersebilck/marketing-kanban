<script setup lang="ts">
import { onMounted, ref } from "vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import {
  NOTIFICATION_GROUPS,
  notificationService,
  type NotificationEvent,
  type NotificationPreference,
} from "@/services/notifications";

const toast = useAppToast();

const mine = ref<Record<string, NotificationPreference>>({});
const loading = ref(true);
const failed = ref<string | null>(null);

async function load() {
  loading.value = true;
  failed.value = null;
  try {
    const own = await notificationService.mine();
    mine.value = Object.fromEntries(own.map((p) => [p.event, p]));
  } catch (err) {
    failed.value = toApiError(err).message;
  } finally {
    loading.value = false;
  }
}
onMounted(load);

const onOff = (on: boolean) => (on ? "On" : "Off");
const ownValue = (event: NotificationEvent) => {
  const enabled = mine.value[event]?.enabled;
  return enabled === null || enabled === undefined ? "default" : enabled ? "on" : "off";
};

/**
 * Each row saves by itself. An answer only updates the row it saved (a change to another row made
 * meanwhile stays), and only when it is that row's newest request.
 */
const latest: Record<string, number> = {};

async function setMine(event: NotificationEvent, value: unknown) {
  const enabled = value === "default" ? null : value === "on";
  const previous = mine.value[event];
  if (!previous) return;
  mine.value[event] = { ...previous, enabled };
  const request = (latest[`mine:${event}`] = (latest[`mine:${event}`] ?? 0) + 1);
  try {
    const saved = (await notificationService.setMine(event, enabled)).find((p) => p.event === event);
    if (saved && latest[`mine:${event}`] === request) mine.value[event] = saved;
  } catch (err) {
    toast.error(toApiError(err).message);
    if (latest[`mine:${event}`] === request) mine.value[event] = previous;
  }
}

</script>

<template>
  <SettingsLayout>
    <LoadingState v-if="loading" label="Loading notifications" />
    <ErrorState v-else-if="failed" :message="failed" @retry="load" />
    <template v-else>
      <SettingsSection
        title="Your email notifications"
        description="Everything also shows under the bell at the top, whatever you choose here. Choose per kind whether it's emailed too: the workspace default, on or off."
        flush
        data-testid="my-notifications"
      >
        <div v-for="g in NOTIFICATION_GROUPS" :key="g.title" class="border-t first:border-t-0">
          <div class="bg-muted/50 px-5 py-3 sm:px-6">
            <h4 class="text-sm font-semibold">{{ g.title }}</h4>
            <p class="text-xs text-muted-foreground">{{ g.hint }}</p>
          </div>
          <ul class="divide-y">
            <li v-for="e in g.events" :key="e.event" class="flex flex-col gap-2 px-5 py-3.5 sm:flex-row sm:items-center sm:justify-between sm:gap-4 sm:px-6">
              <div class="min-w-0">
                <p class="text-sm font-medium">{{ e.label }}</p>
                <p class="text-sm text-muted-foreground">{{ e.description }}</p>
              </div>
              <!-- Keyed by the default: the trigger keeps an item's old text when only that text changes. -->
              <Select
                :key="`${e.event}:${mine[e.event]?.default}`"
                :model-value="ownValue(e.event)"
                @update:model-value="(v) => setMine(e.event, v)"
              >
                <SelectTrigger size="sm" class="w-full shrink-0 sm:w-36" :aria-label="e.label" :data-testid="`mine-${e.event}`">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="default">Default ({{ onOff(mine[e.event]?.default ?? true) }})</SelectItem>
                  <SelectItem value="on">On</SelectItem>
                  <SelectItem value="off">Off</SelectItem>
                </SelectContent>
              </Select>
            </li>
          </ul>
        </div>
      </SettingsSection>
    </template>
  </SettingsLayout>
</template>
