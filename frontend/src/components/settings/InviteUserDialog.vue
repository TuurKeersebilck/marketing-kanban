<script setup lang="ts">
import { computed, ref, watch } from "vue";
import BoardMark from "@/components/common/BoardMark.vue";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { inviteTimeLeft, isExpired } from "@/lib/inviteTime";
import { inviteService, type InviteBoard, type OpenInvite } from "@/services/invites";
import type { BoardRole, WorkspaceRole } from "@/services/users";
import { useWorkspaceStore } from "@/stores/workspace";

const props = defineProps<{
  /** The open invitation to change (#199); without one the dialog makes a new one. */
  invite?: OpenInvite | null;
  /** Every open invitation, to point at the one that is already there. */
  invites?: OpenInvite[];
}>();
/** `saved`: the list of invitations is out of date. `change`: change this one instead. */
const emit = defineEmits<{ saved: []; change: [invite: OpenInvite] }>();
const open = defineModel<boolean>("open", { required: true });

const workspace = useWorkspaceStore();
const toast = useAppToast();
const email = ref("");
const role = ref<WorkspaceRole>("Member");
/** The chosen boards with the role on each; a board that isn't in here isn't chosen. */
const chosen = ref<Record<string, BoardRole>>({});
const touched = ref(false);

function toggle(boardId: string, on: boolean) {
  const { [boardId]: _, ...rest } = chosen.value;
  chosen.value = on ? { ...rest, [boardId]: "Member" } : rest;
}

// Fills the form each time the dialog opens.
watch([open, () => props.invite], ([isOpen]) => {
  if (isOpen) {
    email.value = props.invite?.email ?? "";
    role.value = props.invite?.workspaceRole ?? "Member";
    chosen.value = Object.fromEntries((props.invite?.boards ?? []).map((b) => [b.boardId, b.role]));
    touched.value = false;
    error.value = null;
    if (!workspace.boardsLoaded) void workspace.loadBoards();
  }
});

/** Archived boards only when the invitation already has them, so saving doesn't take them off unseen. */
const boards = computed(() =>
  workspace.allBoards.filter((b) => !b.isArchived || props.invite?.boards.some((x) => x.boardId === b.id)),
);

const { execute: send, loading, error } = useApiCall((e: string, r: WorkspaceRole, b: InviteBoard[]): Promise<{ email: string }> =>
  props.invite ? inviteService.change(props.invite, r, b) : inviteService.inviteToWorkspace(e, r, b),
);
/** Refused because there already is one: what to change instead. */
const existing = computed(() =>
  error.value?.code === "ALREADY_INVITED"
    ? props.invites?.find((i) => i.email.toLowerCase() === email.value.trim().toLowerCase())
    : undefined,
);

const emailError = computed(() => {
  if (!touched.value) return null;
  const value = email.value.trim();
  if (!value) return "Enter an email address.";
  if (!/^[^\s@]+@[^\s@]+$/.test(value)) return "Enter a valid email address.";
  return error.value?.fieldErrors.email?.[0] ?? null;
});
/** USER_EXISTS, ALREADY_INVITED and anything else that isn't about the address field. */
const formError = computed(() => {
  if (!error.value || error.value.fieldErrors.email) return null;
  return Object.values(error.value.fieldErrors)[0]?.[0] ?? error.value.message;
});

const outdated = computed(() => ["ALREADY_INVITED", "INVITE_NOT_FOUND", "INVITE_CHANGED"].includes(error.value?.code ?? ""));

async function submit() {
  touched.value = true;
  error.value = null;
  if (emailError.value || loading.value) return;
  const access = role.value === "Admin" ? [] : Object.entries(chosen.value).map(([boardId, r]) => ({ boardId, role: r }));
  const result = await send(email.value.trim(), role.value, access);
  if (!result) {
    // Someone else invited them, or they just accepted.
    if (outdated.value) emit("saved");
    return;
  }
  toast.success(props.invite ? `Invitation for ${result.email} changed` : `Invitation sent to ${result.email}`);
  emit("saved");
  open.value = false;
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogContent class="sm:max-w-md">
      <DialogHeader>
        <DialogTitle>{{ invite ? "Change invitation" : "Invite someone" }}</DialogTitle>
        <DialogDescription v-if="invite">
          {{
            isExpired(invite.expiresAt)
              ? "This invitation has expired. What you set here counts once you choose Send again."
              : "They get no new email: the link they have keeps working, and gives what you set here."
          }}
        </DialogDescription>
        <DialogDescription v-else>
          They get an email to {{ workspace.signInMethod === "Google" ? "sign in with the Google account of this address" : "choose a name and password" }}. What you set here is
          ready when they accept.
        </DialogDescription>
      </DialogHeader>

      <form class="flex min-w-0 flex-col gap-4" novalidate @submit.prevent="submit">
        <div
          v-if="existing"
          role="alert"
          data-testid="invite-existing"
          class="flex flex-wrap items-center justify-between gap-2 rounded-md border bg-muted/50 px-3 py-2 text-sm"
        >
          <span>Already invited: {{ inviteTimeLeft(existing.expiresAt).toLowerCase() }}.</span>
          <Button type="button" variant="outline" size="sm" data-testid="invite-change-existing" @click="emit('change', existing)">Change that invitation</Button>
        </div>
        <p
          v-else-if="formError"
          role="alert"
          data-testid="invite-error"
          class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive"
        >
          {{ formError }}
        </p>
        <div class="flex flex-col gap-1.5">
          <Label for="invite-email">Email</Label>
          <Input
            id="invite-email"
            v-model="email"
            type="email"
            autocomplete="off"
            :disabled="!!invite"
            placeholder="name@company.com"
            :aria-invalid="!!emailError"
            data-testid="invite-email"
          />
          <p v-if="emailError" class="text-xs text-destructive">{{ emailError }}</p>
        </div>

        <div class="flex flex-col gap-1.5">
          <Label for="invite-role">Workspace role</Label>
          <Select v-model="role">
            <SelectTrigger id="invite-role" class="w-full" data-testid="invite-role"><SelectValue /></SelectTrigger>
            <SelectContent>
              <SelectItem value="Member">Member: only the boards they are on</SelectItem>
              <SelectItem value="Admin">Admin: every board, users and settings</SelectItem>
            </SelectContent>
          </Select>
        </div>

        <p v-if="role === 'Admin'" class="text-sm text-muted-foreground" data-testid="invite-admin-note">
          Admins can open and manage every board.
        </p>
        <fieldset v-else class="flex min-w-0 flex-col gap-1.5" data-testid="invite-boards">
          <legend class="mb-1.5 text-sm font-medium">Boards <span class="font-normal text-muted-foreground">(optional)</span></legend>
          <p v-if="!boards.length" class="text-sm text-muted-foreground">
            {{ workspace.boardsLoaded ? "There are no boards yet." : workspace.boardsLoading ? "Loading boards..." : "The boards can't be shown right now. Close this and try again." }}
          </p>
          <ul v-else class="max-h-60 divide-y overflow-y-auto rounded-md border">
            <li v-for="board in boards" :key="board.id" class="flex h-12 items-center gap-2 pr-2">
              <label class="flex h-full min-w-0 flex-1 cursor-pointer items-center gap-2.5 pl-3 text-sm">
                <input
                  type="checkbox"
                  class="size-4 shrink-0 accent-primary"
                  :checked="board.id in chosen"
                  :data-testid="`invite-board-${board.prefix}`"
                  @change="toggle(board.id, ($event.target as HTMLInputElement).checked)"
                />
                <BoardMark :prefix="board.prefix" />
                <span class="truncate">{{ board.name }}</span>
                <span v-if="board.isArchived" class="shrink-0 text-xs text-muted-foreground">archived</span>
              </label>
              <Select v-if="chosen[board.id]" v-model="chosen[board.id]">
                <SelectTrigger size="sm" class="w-34 shrink-0" :aria-label="`Role on ${board.name}`"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="Member">Member</SelectItem>
                  <SelectItem value="Admin">Board admin</SelectItem>
                </SelectContent>
              </Select>
            </li>
          </ul>
        </fieldset>

        <DialogFooter>
          <Button type="button" variant="outline" @click="open = false">Cancel</Button>
          <Button type="submit" :disabled="loading" data-testid="invite-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            {{ invite ? "Save" : "Send invitation" }}
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
</template>
