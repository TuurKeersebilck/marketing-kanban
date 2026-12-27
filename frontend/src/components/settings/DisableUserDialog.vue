<script setup lang="ts">
import { computed, ref, watch } from "vue";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Checkbox } from "@/components/ui/checkbox";
import { Label } from "@/components/ui/label";
import { isExpired } from "@/lib/inviteTime";
import type { OpenInvite } from "@/services/invites";
import type { WorkspaceUser } from "@/services/users";

/** Asks before disabling someone, and what to do with the invitations they sent that still work (#233). */
const props = defineProps<{
  user: WorkspaceUser | null;
  invites: OpenInvite[];
  /** Until they are read, the ones listed can be out of date, or missing. */
  invitesState: "loading" | "ready" | "failed";
}>();
const open = defineModel<boolean>("open", { required: true });
const emit = defineEmits<{ confirm: [withdrawInvites: boolean] }>();

const sent = computed(() => props.invites.filter((i) => i.invitedById === props.user?.id && !isExpired(i.expiresAt)));
const withdrawText = computed(() => (sent.value.length === 1 ? "Withdraw this invitation too" : "Withdraw these invitations too"));
/** Off every time: they may still be wanted, so withdrawing is always a choice. */
const withdraw = ref(false);
watch(open, (isOpen) => {
  if (isOpen) withdraw.value = false;
});

function gives(invite: OpenInvite) {
  if (invite.workspaceRole === "Admin") return "Workspace Admin";
  return invite.boards.map((b) => (b.role === "Admin" ? `${b.name} (admin)` : b.name)).join(", ") || "No boards";
}
</script>

<template>
  <AlertDialog v-model:open="open">
    <AlertDialogContent class="max-h-[calc(100dvh-2rem)] overflow-y-auto">
      <AlertDialogHeader>
        <AlertDialogTitle>Disable {{ user?.displayName }}?</AlertDialogTitle>
        <AlertDialogDescription>
          They are signed out everywhere, can't sign in and get no more email. Their tickets keep showing them as
          assignee. You can enable them again later.
          <span role="status">
            <span v-if="sent.length" class="mt-3 block">
              {{ sent.length === 1 ? "One invitation they sent still works" : `${sent.length} invitations they sent still work` }},
              also after you disable them.
            </span>
            <span v-else-if="invitesState === 'loading'" class="mt-3 block" data-testid="sent-invites-loading">
              Checking the invitations they sent…
            </span>
            <span v-else-if="invitesState === 'failed'" class="mt-3 block" data-testid="sent-invites-unknown">
              The invitations they sent can't be shown right now. Any that are still open keep working.
            </span>
          </span>
        </AlertDialogDescription>
      </AlertDialogHeader>
      <div v-if="sent.length" class="flex min-w-0 flex-col gap-4">
        <!-- Focusable, so a long list also scrolls with the keyboard. -->
        <ul
          class="max-h-44 divide-y overflow-y-auto rounded-xl border bg-muted/40 text-sm outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
          tabindex="0"
          aria-label="Invitations that still work"
          data-testid="sent-invites"
        >
          <li v-for="invite in sent" :key="invite.id" class="px-3.5 py-2.5">
            <div class="truncate font-medium" :title="invite.email">{{ invite.email }}</div>
            <div class="truncate text-xs text-muted-foreground" :title="gives(invite)">{{ gives(invite) }}</div>
          </li>
        </ul>
        <div class="flex items-center gap-2.5">
          <!-- Its name for a screen reader: the checkbox reads its label only once, and the list can grow after that. -->
          <Checkbox id="withdraw-invites" v-model="withdraw" :aria-label="withdrawText" class="relative after:absolute after:-inset-2.5" data-testid="withdraw-invites" />
          <Label for="withdraw-invites" class="leading-snug">{{ withdrawText }}</Label>
        </div>
      </div>
      <AlertDialogFooter>
        <AlertDialogCancel>Cancel</AlertDialogCancel>
        <AlertDialogAction
          class="bg-destructive text-white hover:bg-destructive/90"
          :disabled="invitesState === 'loading'"
          data-testid="confirm-disable"
          @click="emit('confirm', withdraw && sent.length > 0)"
        >
          Disable
        </AlertDialogAction>
      </AlertDialogFooter>
    </AlertDialogContent>
  </AlertDialog>
</template>
