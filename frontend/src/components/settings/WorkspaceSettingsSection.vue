<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { Building2, Loader2, Trash2, Upload } from "@lucide/vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import WorkspaceLogo from "@/components/layout/WorkspaceLogo.vue";
import TimeZonePicker from "./TimeZonePicker.vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { useWorkspaceStore } from "@/stores/workspace";
import { LOGO_TYPES, MAX_LOGO_BYTES, workspaceService, type WorkspaceSettings } from "@/services/workspace";

const toast = useAppToast();
const workspace = useWorkspaceStore();

const settings = ref<WorkspaceSettings | null>(null);
const name = ref("");
const fileInput = ref<HTMLInputElement | null>(null);

const { execute: fetchSettings, loading, error: loadError } = useApiCall(() => workspaceService.settings());
const { execute: save, loading: saving, error: saveError } = useApiCall(
  (n: string, tz: string) => workspaceService.update(n, tz),
);
const { execute: upload, loading: uploading } = useApiCall((f: File) => workspaceService.uploadLogo(f), { errorToast: true });
const { execute: removeLogo, loading: removing } = useApiCall(() => workspaceService.removeLogo(), { errorToast: true });

async function load() {
  const result = await fetchSettings();
  if (result) apply(result);
}
onMounted(load);

/** Keeps the sidebar and login page in step with what the server now has. */
function apply(result: WorkspaceSettings, sentName?: string) {
  settings.value = result;
  // Don't overwrite a name typed while this request was on its way.
  if (sentName === undefined || name.value.trim() === sentName) name.value = result.name;
  workspace.setInfo(result);
}

const nameError = computed(() => {
  if (!name.value.trim()) return "Enter a name.";
  if (name.value.trim().length > 100) return "Use at most 100 characters.";
  return saveError.value?.fieldErrors.name?.[0] ?? null;
});

/**
 * Fields save themselves: the name on blur or Enter, the timezone when picked. One save at a time,
 * because each sends both fields from `settings`, which is stale until the previous answer arrives.
 * The name stays editable meanwhile; a name changed during a save is saved right after it.
 */
let saveNameAgain = false;
async function saveName() {
  if (!settings.value || nameError.value || name.value.trim() === settings.value.name) return;
  if (saving.value) {
    saveNameAgain = true;
    return;
  }
  const sent = name.value.trim();
  const result = await save(sent, settings.value.timeZone);
  if (result) {
    apply(result, sent);
    toast.success("Workspace name saved");
  }
  await flushQueuedName();
}

async function flushQueuedName() {
  if (!saveNameAgain) return;
  saveNameAgain = false;
  await saveName();
}

async function saveTimeZone(timeZone: string) {
  if (saving.value || !settings.value || timeZone === settings.value.timeZone) return;
  const sentName = settings.value.name;
  const result = await save(sentName, timeZone);
  if (result) {
    apply(result, sentName);
    toast.success(`Timezone set to ${timeZone.replaceAll("_", " ")}`);
  } else if (saveError.value) {
    toast.error(saveError.value.fieldErrors.timeZone?.[0] ?? saveError.value.message);
  }
  await flushQueuedName();
}

async function onFile(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = ""; // picking the same file again must fire change again
  if (!file) return;
  // Mirrors the server's rules for a quick answer; the server checks the bytes itself.
  if (!LOGO_TYPES.includes(file.type)) return toast.error("Use a PNG, JPEG or WebP image.");
  if (file.size > MAX_LOGO_BYTES) return toast.error("The logo can be at most 2 MB.");
  const result = await upload(file);
  if (result) {
    apply(result);
    toast.success("Logo updated");
  }
}

async function onRemoveLogo() {
  const result = await removeLogo();
  if (result) {
    apply(result);
    toast.success("Logo removed");
  }
}
</script>

<template>
  <section class="rounded-xl border bg-card p-5" data-testid="workspace-settings">
    <div class="mb-5 flex items-start gap-3">
      <div class="rounded-md bg-muted p-2"><Building2 class="size-4" /></div>
      <div>
        <h2 class="font-medium">Workspace</h2>
        <p class="text-sm text-muted-foreground">Shown in the sidebar, on the sign-in page and in every email.</p>
      </div>
    </div>

    <LoadingState v-if="loading && !settings" :rows="3" label="Loading workspace settings" />
    <ErrorState v-else-if="loadError && !settings" :message="loadError.message" @retry="load" />

    <div v-else-if="settings" class="flex flex-col gap-5">
      <div class="flex flex-col gap-1.5">
        <Label for="workspace-name">Name</Label>
        <div class="flex items-center gap-2">
          <Input
            id="workspace-name"
            v-model="name"
            maxlength="100"
            class="sm:w-72"
            :aria-invalid="!!nameError"
            data-testid="workspace-name-input"
            @blur="saveName"
            @keydown.enter.prevent="saveName"
          />
          <Loader2 v-if="saving" class="size-4 animate-spin text-muted-foreground" />
        </div>
        <p v-if="nameError" class="text-xs text-destructive">{{ nameError }}</p>
      </div>

      <div class="flex flex-col gap-1.5">
        <Label for="workspace-timezone">Timezone</Label>
        <TimeZonePicker
          id="workspace-timezone"
          :model-value="settings.timeZone"
          :disabled="saving"
          @update:model-value="saveTimeZone"
        />
        <p class="text-xs text-muted-foreground">Decides when "today" starts for due dates, reminders and recurring tickets.</p>
      </div>

      <div class="flex flex-col gap-1.5">
        <span class="text-sm font-medium">Logo</span>
        <div class="flex flex-wrap items-center gap-3">
          <WorkspaceLogo :name="settings.name" :logo-url="settings.logoUrl" class="size-12!" />
          <input
            ref="fileInput"
            type="file"
            :accept="LOGO_TYPES.join(',')"
            class="hidden"
            data-testid="logo-input"
            @change="onFile"
          />
          <Button variant="outline" size="sm" :disabled="uploading" data-testid="logo-upload" @click="fileInput?.click()">
            <Loader2 v-if="uploading" class="size-4 animate-spin" />
            <Upload v-else class="size-4" />
            {{ settings.logoUrl ? "Replace" : "Upload" }}
          </Button>
          <Button
            v-if="settings.logoUrl"
            variant="ghost"
            size="sm"
            :disabled="removing"
            data-testid="logo-remove"
            @click="onRemoveLogo"
          >
            <Trash2 class="size-4" /> Remove
          </Button>
        </div>
        <p class="text-xs text-muted-foreground">PNG, JPEG or WebP, at most 2 MB. A square image looks best.</p>
      </div>
    </div>
  </section>
</template>
