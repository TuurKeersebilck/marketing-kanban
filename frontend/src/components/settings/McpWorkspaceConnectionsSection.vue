<script setup lang="ts">
import { onMounted, ref } from "vue";
import { Loader2, Unplug } from "@lucide/vue";
import SettingsSection from "./SettingsSection.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import {
  AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { fullDateTime, relativeTime } from "@/lib/relativeTime";
import { mcpService, type McpWorkspaceConnection } from "@/services/mcp";

/**
 * Whose AI assistants are connected (#164), for Workspace Admins, with a way to end one, like Google Workspace
 * or Microsoft 365 show the apps people connected. What an assistant did stays visible only to its owner.
 */
const toast = useAppToast();
const connections = ref<McpWorkspaceConnection[] | null>(null);
const { execute: load, error: loadError } = useApiCall(() => mcpService.all());
const { execute: disconnectCall, loading: disconnecting } = useApiCall(
  async (id: string) => {
    await mcpService.disconnectAny(id);
    return true;
  },
  { errorToast: true },
);

async function refresh() {
  const result = await load();
  if (result) connections.value = result;
}
onMounted(refresh);

const ending = ref<McpWorkspaceConnection | null>(null);
async function disconnect() {
  const connection = ending.value;
  if (!connection || !(await disconnectCall(connection.id))) return;
  ending.value = null;
  connections.value = connections.value?.filter((c) => c.id !== connection.id) ?? null;
  toast.success(`${connection.clientName} of ${connection.userName} disconnected`);
}
</script>

<template>
  <SettingsSection
    title="Connected assistants"
    description="Whose assistant is connected to their account. What it did is shown only to that person."
    :flush="!!connections?.length"
    data-testid="workspace-mcp"
  >
    <ErrorState v-if="loadError && !connections" :message="loadError.message" @retry="refresh" />
    <LoadingState v-else-if="!connections" :rows="2" label="Loading connected assistants" />
    <p v-else-if="!connections.length" class="text-sm text-muted-foreground" data-testid="workspace-mcp-none">Nobody has connected an assistant.</p>
    <ul v-else class="divide-y">
      <li v-for="c in connections" :key="c.id" class="flex items-start justify-between gap-3 px-5 py-3.5 sm:px-6" data-testid="workspace-mcp-connection">
        <div class="min-w-0">
          <p class="text-sm font-medium break-words">{{ c.userName }} <span class="font-normal text-muted-foreground">· {{ c.clientName }}</span></p>
          <p class="text-xs break-words text-muted-foreground">
            {{ c.canWrite ? "Can read and make changes" : "Can only read" }} · {{ c.redirectHost }} ·
            <span v-if="c.lastUsedAt" :title="fullDateTime(c.lastUsedAt)">last used {{ relativeTime(c.lastUsedAt) }}</span>
            <span v-else>not used yet</span>
          </p>
        </div>
        <Button variant="outline" size="sm" class="shrink-0" data-testid="workspace-mcp-disconnect" @click="ending = c"><Unplug class="size-4" /> Disconnect</Button>
      </li>
    </ul>

    <AlertDialog :open="!!ending" @update:open="(open) => !open && !disconnecting && (ending = null)">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Disconnect {{ ending?.clientName }} of {{ ending?.userName }}?</AlertDialogTitle>
          <AlertDialogDescription>It loses access at once. What it did on tickets stays. {{ ending?.userName }} can connect it again, unless you switch AI assistants off or disable their account.</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel :disabled="disconnecting">Cancel</AlertDialogCancel>
          <Button variant="destructive" :disabled="disconnecting" data-testid="workspace-mcp-disconnect-confirm" @click="disconnect">
            <Loader2 v-if="disconnecting" class="size-4 animate-spin" /> Disconnect
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </SettingsSection>
</template>
