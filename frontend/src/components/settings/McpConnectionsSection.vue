<script setup lang="ts">
import { onMounted, ref } from "vue";
import { Copy, Loader2, Unplug } from "@lucide/vue";
import SettingsSection from "./SettingsSection.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import HelpLink from "@/help/HelpLink.vue";
import {
  AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { fullDateTime, relativeTime } from "@/lib/relativeTime";
import { copyText } from "@/lib/ticketLink";
import { useAuthStore } from "@/stores/auth";
import { mcpService, type McpCall, type McpConnection, type McpOverview } from "@/services/mcp";

/**
 * The user's own AI assistants (#156, #164): the address to connect one, and what each did. While a workspace
 * admin has them switched off it says so, and where an admin switches them on.
 */
const auth = useAuthStore();
const toast = useAppToast();
const overview = ref<McpOverview | null>(null);
const { execute: load, error: loadError } = useApiCall(() => mcpService.mine());
const { execute: disconnectCall, loading: disconnecting } = useApiCall(
  async (id: string) => {
    await mcpService.disconnect(id);
    return true;
  },
  { errorToast: true },
);

async function refresh() {
  const result = await load();
  if (result) overview.value = result;
}
onMounted(refresh);

async function copyUrl() {
  if (await copyText(overview.value!.url)) toast.success("Address copied");
  else toast.error("Couldn't copy. Select the address and copy it yourself.");
}

const ending = ref<McpConnection | null>(null);
async function disconnect() {
  const connection = ending.value;
  if (!connection || !(await disconnectCall(connection.id))) return;
  ending.value = null;
  if (overview.value) overview.value.connections = overview.value.connections.filter((c) => c.id !== connection.id);
  toast.success(`${connection.clientName} disconnected`);
}

const NAMES: Record<string, string> = {
  create_ticket: "Created a ticket",
  update_ticket: "Edited a ticket",
  move_ticket: "Moved a ticket",
  assign_ticket: "Assigned a ticket",
  unassign_ticket: "Unassigned a ticket",
  set_reporter: "Changed the reporter",
  add_label: "Added a label",
  remove_label: "Removed a label",
  set_field: "Filled in a field",
  duplicate_ticket: "Duplicated a ticket",
  archive_ticket: "Archived a ticket",
  restore_ticket: "Restored a ticket",
  watch_ticket: "Started watching a ticket",
  unwatch_ticket: "Stopped watching a ticket",
  add_comment: "Commented",
  edit_comment: "Edited a comment",
  report_feedback: "Sent feedback about the app",
};
const label = (call: McpCall) =>
  (call.error ? `Failed: ${call.tool.replaceAll("_", " ")}` : (NAMES[call.tool] ?? call.tool.replaceAll("_", " "))) + (call.target ? ` · ${call.target}` : "");
</script>

<template>
  <SettingsSection
    title="AI assistants"
    description="Let an assistant such as Claude work with your tickets, as you."
    data-testid="account-mcp"
  >
    <ErrorState v-if="loadError && !overview" :message="loadError.message" @retry="refresh" />
    <LoadingState v-else-if="!overview" :rows="2" label="Loading your AI assistants" />
    <div v-else-if="!overview.enabled" class="space-y-2 text-sm text-muted-foreground" data-testid="mcp-off">
      <p class="font-medium text-foreground">Switched off for this workspace</p>
      <p v-if="auth.can('WorkspaceManageSettings')">
        You can switch them on under
        <RouterLink to="/settings/workspace/assistants" class="underline decoration-ring decoration-2 underline-offset-2 hover:text-foreground">Workspace, AI assistants</RouterLink>.
      </p>
      <p v-else>A Workspace Admin can switch them on.</p>
      <p><HelpLink to="assistants" class="underline decoration-ring decoration-2 underline-offset-2 hover:text-foreground">How it works</HelpLink></p>
    </div>
    <div v-else class="flex flex-col gap-6">
      <div class="flex flex-col gap-1.5">
        <Label for="mcp-url">Address</Label>
        <div class="flex items-center gap-2">
          <Input id="mcp-url" :model-value="overview.url" readonly class="font-mono text-xs sm:w-96" data-testid="mcp-url" @focus="($event.target as HTMLInputElement).select()" />
          <Button variant="outline" size="sm" data-testid="mcp-copy" @click="copyUrl"><Copy class="size-4" /> Copy</Button>
        </div>
        <p class="text-xs text-muted-foreground">
          In your assistant, add a custom connector with this address. It brings you back here to approve.
          <HelpLink to="assistants" class="underline decoration-ring decoration-2 underline-offset-2 hover:text-foreground">Step by step</HelpLink>
        </p>
      </div>

      <div>
        <h4 class="text-sm font-medium">Connected</h4>
        <p v-if="!overview.connections.length" class="mt-1 text-sm text-muted-foreground" data-testid="mcp-none">Nothing is connected to your account.</p>
        <ul v-else class="mt-2 divide-y rounded-lg border">
          <li v-for="c in overview.connections" :key="c.id" class="p-4" data-testid="mcp-connection">
            <div class="flex items-start justify-between gap-3">
              <div class="min-w-0">
                <p class="text-sm font-medium break-words">{{ c.clientName }}</p>
                <p class="text-xs break-words text-muted-foreground">
                  {{ c.canWrite ? "Can read and make changes" : "Can only read" }} · {{ c.redirectHost }} ·
                  <span v-if="c.lastUsedAt" :title="fullDateTime(c.lastUsedAt)">last used {{ relativeTime(c.lastUsedAt) }}</span>
                  <span v-else>not used yet</span>
                </p>
              </div>
              <Button variant="outline" size="sm" class="shrink-0" data-testid="mcp-disconnect" @click="ending = c"><Unplug class="size-4" /> Disconnect</Button>
            </div>
            <details v-if="c.calls.length" class="mt-3 text-sm">
              <summary class="w-fit rounded-md text-xs text-muted-foreground outline-none hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80">Recent changes and errors</summary>
              <ul class="mt-2 space-y-2">
                <li v-for="(call, i) in c.calls" :key="i" class="text-xs" data-testid="mcp-call">
                  <span :class="call.error ? 'text-destructive' : ''">{{ label(call) }}</span>
                  <span class="text-muted-foreground" :title="fullDateTime(call.at)"> · {{ relativeTime(call.at) }}</span>
                  <span v-if="call.error" class="block break-words text-muted-foreground">{{ call.error }}</span>
                </li>
              </ul>
            </details>
          </li>
        </ul>
      </div>
    </div>

    <AlertDialog :open="!!ending" @update:open="(open) => !open && !disconnecting && (ending = null)">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Disconnect {{ ending?.clientName }}?</AlertDialogTitle>
          <AlertDialogDescription>It loses access at once. What it did on tickets stays. You can connect it again whenever you like.</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel :disabled="disconnecting">Cancel</AlertDialogCancel>
          <Button variant="destructive" :disabled="disconnecting" data-testid="mcp-disconnect-confirm" @click="disconnect">
            <Loader2 v-if="disconnecting" class="size-4 animate-spin" /> Disconnect
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </SettingsSection>
</template>
