<script setup lang="ts">
import { onMounted, ref } from "vue";
import { Bell, Building2 } from "@lucide/vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import SettingsTabs from "@/components/settings/SettingsTabs.vue";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { useAuthStore } from "@/stores/auth";
import {
  NOTIFICATION_GROUPS,
  notificationService,
  type NotificationEvent,
  type NotificationPreference,
} from "@/services/notifications";

const auth = useAuthStore();
const toast = useAppToast();
const isAdmin = () => auth.can("WorkspaceManageSettings");

const mine = ref<Record<string, NotificationPreference>>({});
const defaults = ref<Record<string, boolean>>({});
const loading = ref(true);
const failed = ref<string | null>(null);

async function load() {
  loading.value = true;
  failed.value = null;
  try {
    const [own, workspace] = await Promise.all([
      notificationService.mine(),
      isAdmin() ? notificationService.defaults() : Promise.resolve(null),
    ]);
    mine.value = Object.fromEntries(own.map((p) => [p.event, p]));
    defaults.value = Object.fromEntries((workspace ?? own.map((p) => ({ event: p.event, enabled: p.default }))).map((d) => [d.event, d.enabled]));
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
/** Requests still out per row: an answer for another row doesn't overwrite a row being saved. */
const pending: Record<string, number> = {};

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

async function setDefault(event: NotificationEvent, value: unknown) {
  const enabled = value === "on";
  const previous = defaults.value[event]!;
  defaults.value[event] = enabled;
  const key = `default:${event}`;
  const request = (latest[key] = (latest[key] ?? 0) + 1);
  pending[key] = (pending[key] ?? 0) + 1;
  try {
    const all = await notificationService.setDefault(event, enabled);
    pending[key]!--;
    // The answer has every default, also ones another admin just changed: take those of rows not being
    // saved here, and this row's when this is its newest request. Your own "Default (…)" labels follow.
    for (const d of all) {
      const rowKey = `default:${d.event}`;
      if (d.event === event ? latest[rowKey] !== request : (pending[rowKey] ?? 0) > 0) continue;
      defaults.value[d.event] = d.enabled;
      const own = mine.value[d.event];
      if (own) mine.value[d.event] = { ...own, default: d.enabled };
    }
  } catch (err) {
    pending[key]!--;
    toast.error(toApiError(err).message);
    if (latest[key] === request) defaults.value[event] = previous;
  }
}
</script>

<template>
  <div class="mx-auto flex w-full max-w-3xl flex-col gap-6 p-4 sm:p-6">
    <SettingsTabs />
    <LoadingState v-if="loading" label="Loading notifications" />
    <ErrorState v-else-if="failed" :message="failed" @retry="load" />
    <template v-else>
      <section class="rounded-xl border bg-card p-5" data-testid="my-notifications">
        <div class="mb-4 flex items-start gap-3">
          <div class="rounded-md bg-muted p-2"><Bell class="size-4" /></div>
          <div>
            <h2 class="font-medium">Your email notifications</h2>
            <p class="text-sm text-muted-foreground">
              Everything also shows under the bell at the top, whatever you choose here. Choose per kind whether it's
              emailed too: the workspace default, on or off.
            </p>
          </div>
        </div>
        <div class="flex flex-col gap-5">
          <div v-for="g in NOTIFICATION_GROUPS" :key="g.title">
            <h3 class="text-sm font-semibold">{{ g.title }}</h3>
            <p class="text-xs text-muted-foreground">{{ g.hint }}</p>
            <ul class="divide-y mt-1">
              <li v-for="e in g.events" :key="e.event" class="flex items-center justify-between gap-4 py-3">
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
                  <SelectTrigger size="sm" class="w-36 shrink-0" :aria-label="e.label" :data-testid="`mine-${e.event}`">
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
        </div>
      </section>

      <section v-if="isAdmin()" class="rounded-xl border bg-card p-5" data-testid="notification-defaults">
        <div class="mb-4 flex items-start gap-3">
          <div class="rounded-md bg-muted p-2"><Building2 class="size-4" /></div>
          <div>
            <h2 class="font-medium">Defaults for everyone</h2>
            <p class="text-sm text-muted-foreground">What people get until they choose for themselves.</p>
          </div>
        </div>
        <div class="flex flex-col gap-5">
          <div v-for="g in NOTIFICATION_GROUPS" :key="g.title">
            <h3 class="text-sm font-semibold">{{ g.title }}</h3>
            <p class="text-xs text-muted-foreground">{{ g.hint }}</p>
            <ul class="divide-y mt-1">
              <li v-for="e in g.events" :key="e.event" class="flex items-center justify-between gap-4 py-3">
                <p class="text-sm font-medium">{{ e.label }}</p>
                <Select :model-value="defaults[e.event] ? 'on' : 'off'" @update:model-value="(v) => setDefault(e.event, v)">
                  <SelectTrigger size="sm" class="w-36 shrink-0" :aria-label="`${e.label} default`" :data-testid="`default-${e.event}`">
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
        </div>
      </section>
    </template>
  </div>
</template>
