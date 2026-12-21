<script setup lang="ts">
import { onMounted, ref } from "vue";
import SettingsSection from "./SettingsSection.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import HelpLink from "@/help/HelpLink.vue";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { workspaceService } from "@/services/workspace";

/** The workspace-wide switch for AI assistants (#156). Everyone connects their own under Your account, AI assistants. */
const toast = useAppToast();
const enabled = ref<boolean | null>(null);
const { execute: fetchSettings, error: loadError } = useApiCall(() => workspaceService.settings());
const { execute: save, loading: saving } = useApiCall((on: boolean) => workspaceService.setMcpEnabled(on), { errorToast: true });

async function load() {
  const result = await fetchSettings();
  if (result) enabled.value = result.mcpEnabled;
}
onMounted(load);

async function set(value: unknown) {
  const on = value === "on";
  if (on === enabled.value || saving.value) return;
  const result = await save(on);
  if (!result) return;
  enabled.value = result.mcpEnabled;
  toast.success(on ? "AI assistants allowed" : "AI assistants switched off");
}
</script>

<template>
  <SettingsSection
    title="AI assistants"
    description="Lets people connect an assistant such as Claude to their own account."
    data-testid="mcp-settings"
  >
    <ErrorState v-if="loadError && enabled === null" :message="loadError.message" @retry="load" />
    <LoadingState v-else-if="enabled === null" :rows="1" label="Loading AI assistant settings" />
    <div v-else class="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
      <div class="min-w-0 space-y-2 text-sm text-muted-foreground">
        <Label for="mcp-enabled" class="text-foreground">Allow AI assistants</Label>
        <p>An assistant sees and does only what its user can, and what it reads goes to the company behind it (for Claude, Anthropic). Switching this off stops every connection at once; switching it on again brings them back.</p>
        <p><HelpLink to="assistants" class="underline decoration-ring decoration-2 underline-offset-2 hover:text-foreground">How it works</HelpLink></p>
      </div>
      <Select :model-value="enabled ? 'on' : 'off'" @update:model-value="set">
        <SelectTrigger id="mcp-enabled" size="sm" class="w-full shrink-0 sm:w-28" data-testid="mcp-enabled"><SelectValue /></SelectTrigger>
        <SelectContent>
          <SelectItem value="on">On</SelectItem>
          <SelectItem value="off">Off</SelectItem>
        </SelectContent>
      </Select>
    </div>
  </SettingsSection>
</template>
