<script setup lang="ts">
import { onMounted, ref } from "vue";
import { useRouter } from "vue-router";
import { Ban, CircleCheck, Ellipsis, ShieldOff, UserPlus, UserX, Users } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import OpenInvites from "@/components/settings/OpenInvites.vue";
import DisableUserDialog from "@/components/settings/DisableUserDialog.vue";
import EraseUserDialog from "@/components/settings/EraseUserDialog.vue";
import InviteUserDialog from "@/components/settings/InviteUserDialog.vue";
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import BoardMark from "@/components/common/BoardMark.vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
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
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { useAuthStore } from "@/stores/auth";
import { isExpired } from "@/lib/inviteTime";
import { inviteService, type OpenInvite } from "@/services/invites";
import { userService, type WorkspaceRole, type WorkspaceUser } from "@/services/users";

const auth = useAuthStore();
const router = useRouter();
const toast = useAppToast();

const users = ref<WorkspaceUser[]>([]);
const loaded = ref(false);
const inviteOpen = ref(false);
/** The user whose row is saving, so its controls can't be used twice. */
const busyId = ref<string | null>(null);
/**
 * Waiting for confirmation: disabling someone, or demoting yourself. The target is kept apart from
 * the open flag because AlertDialogAction closes the dialog before its click handler runs.
 */
const disableTarget = ref<WorkspaceUser | null>(null);
const confirmDisableOpen = ref(false);
const confirmSelfDemote = ref(false);

const { execute: fetchUsers, loading, error } = useApiCall(() => userService.list());

async function load() {
  const result = await fetchUsers();
  if (result) {
    users.value = result;
    loaded.value = true;
  }
}

const invites = ref<OpenInvite[]>([]);
/** The one the dialog changes, or null for a new one. */
const changing = ref<OpenInvite | null>(null);
const { execute: fetchInvites } = useApiCall(() => inviteService.list());
const invitesState = ref<"loading" | "ready" | "failed">("loading");

let latest = 0;
async function loadInvites() {
  const call = ++latest;
  invitesState.value = "loading";
  const result = await fetchInvites();
  if (call !== latest) return; // only the newest counts: an older answer can be from before a change
  if (result) invites.value = result;
  invitesState.value = result ? "ready" : "failed";
}

function openInvite(invite: OpenInvite | null) {
  changing.value = invite;
  inviteOpen.value = true;
}

/** An invitation that is gone was perhaps accepted: that person is under People now. */
const reload = () => Promise.all([load(), loadInvites()]);

onMounted(() => {
  if (auth.can("WorkspaceManageUsers")) void reload();
});

const isSelf = (user: WorkspaceUser) => user.id === auth.user?.id;

function replace(updated: WorkspaceUser) {
  users.value = users.value.map((u) => (u.id === updated.id ? updated : u));
}

/** Every change goes through here: one row at a time, errors as a toast. */
const { execute: run } = useApiCall(
  async (user: WorkspaceUser, action: () => Promise<WorkspaceUser>) => {
    busyId.value = user.id;
    try {
      return await action();
    } finally {
      busyId.value = null;
    }
  },
  { errorToast: true },
);

async function onRoleChange(user: WorkspaceUser, value: unknown) {
  const role = value as WorkspaceRole;
  if (role === user.workspaceRole) return;
  if (isSelf(user) && role === "Member") {
    confirmSelfDemote.value = true;
    return;
  }
  await changeRole(user, role);
}

async function changeRole(user: WorkspaceUser, role: WorkspaceRole) {
  const updated = await run(user, () => userService.changeRole(user.id, role));
  if (!updated) return;
  replace(updated);
  toast.success(`${updated.displayName} is now ${role === "Admin" ? "a Workspace Admin" : "a Member"}`);
  if (isSelf(updated)) {
    // Our own permissions changed: this page isn't ours to see anymore.
    await auth.fetchMe();
    await router.push("/settings");
  }
}

async function demoteSelf() {
  const self = users.value.find(isSelf);
  confirmSelfDemote.value = false;
  if (self) await changeRole(self, "Member");
}

function askDisable(user: WorkspaceUser) {
  disableTarget.value = user;
  confirmDisableOpen.value = true;
  void loadInvites(); // the dialog says which ones they sent still work: this page can have been open for a while
}

async function disable(withdrawInvites: boolean) {
  const user = disableTarget.value;
  confirmDisableOpen.value = false;
  if (!user) return;
  const updated = await run(user, () => userService.disable(user.id, withdrawInvites));
  if (!updated) return;
  replace(updated);
  toast.success(withdrawInvites
    ? `${updated.displayName} is disabled, and the invitations they sent are withdrawn`
    : `${updated.displayName} is disabled`);
  if (!withdrawInvites) return;
  invites.value = invites.value.filter((i) => i.invitedById !== user.id || isExpired(i.expiresAt));
  await loadInvites(); // someone else can have sent one of them again
}

async function enable(user: WorkspaceUser) {
  const updated = await run(user, () => userService.enable(user.id));
  if (updated) {
    replace(updated);
    toast.success(`${updated.displayName} can sign in again`);
  }
}

const eraseTarget = ref<WorkspaceUser | null>(null);
const eraseOpen = ref(false);

function askErase(user: WorkspaceUser) {
  eraseTarget.value = user;
  eraseOpen.value = true;
}

async function onErased(user: WorkspaceUser) {
  users.value = users.value.filter((u) => u.id !== user.id);
  toast.success("Personal data erased");
  await loadInvites(); // one they sent now says "Deleted user"
}

const workspace = useWorkspaceStore();
/** The board's prefix for its monogram, when the sidebar list has it. */
const prefixOf = (boardId: string) => workspace.allBoards.find((b) => b.id === boardId)?.prefix ?? null;

function boardsLabel(user: WorkspaceUser) {
  if (user.workspaceRole === "Admin") return "All boards";
  if (user.boards.length === 0) return "No boards";
  return user.boards.map((b) => (b.role === "Admin" ? `${b.name} (admin)` : b.name)).join(", ");
}
</script>

<template>
  <SettingsLayout>
    <template v-if="auth.can('WorkspaceManageUsers')" #actions>
      <Button class="shrink-0" data-testid="invite-user" @click="openInvite(null)">
        <UserPlus class="size-4" />
        Invite
      </Button>
    </template>

    <EmptyState
      v-if="!auth.can('WorkspaceManageUsers')"
      :icon="Users"
      title="No access"
      description="Only Workspace Admins can manage users."
    />

    <div v-else class="flex flex-col gap-10 pt-2">
      <OpenInvites v-if="invites.length" v-model="invites" @change="openInvite" @stale="reload" />
      <ErrorState v-else-if="invitesState === 'failed'" message="The open invitations can't be shown right now." @retry="loadInvites" />
      <section class="flex flex-col gap-5">
        <div class="flex flex-col gap-1">
          <h3 class="font-display text-[1.0625rem] font-semibold tracking-tight">
            People
            <span v-if="loaded" class="count-pill ml-1.5 align-[0.15em] font-sans">{{ users.length }}</span>
          </h3>
          <p class="max-w-2xl text-sm text-muted-foreground">
            Everyone who can sign in. Disabled people can't sign in and get no email, but stay on their tickets.
          </p>
        </div>

        <LoadingState v-if="loading && !loaded" :rows="4" label="Loading users" />
        <ErrorState v-else-if="error && !loaded" :message="error.message" @retry="load" />

        <div v-else class="list-card">
          <Table>
            <TableHeader class="bg-muted/40">
              <TableRow class="hover:bg-transparent">
                <TableHead class="pl-4 sm:pl-5 md:w-2/5">Person</TableHead>
                <TableHead class="w-28 sm:w-40"><span class="sm:hidden">Role</span><span class="hidden sm:inline">Workspace role</span></TableHead>
                <TableHead class="hidden md:table-cell">Boards</TableHead>
                <TableHead class="w-12 pr-3 sm:w-14 sm:pr-4"><span class="sr-only">Actions</span></TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              <TableRow
                v-for="user in users"
                :key="user.id"
                :class="user.isDisabled ? 'text-muted-foreground' : ''"
                :data-testid="`user-row-${user.email}`"
              >
                <TableCell class="max-w-0 min-w-36 pl-4 sm:min-w-48 sm:pl-5">
                  <div class="flex items-center gap-2.5 sm:gap-3">
                    <UserAvatar :name="user.displayName" :url="user.avatarUrl" class="size-8 text-[11px] sm:size-9 sm:text-xs" :class="user.isDisabled ? 'opacity-50 grayscale' : ''" />
                    <div class="min-w-0">
                      <div class="flex items-center gap-2">
                        <span class="truncate font-medium" :class="user.isDisabled ? '' : 'text-foreground'">{{ user.displayName }}</span>
                        <Badge v-if="isSelf(user)" class="border-transparent bg-highlight px-1.5 py-0 text-[11px] font-semibold text-highlight-foreground">You</Badge>
                        <Badge v-if="user.isDisabled" variant="outline" class="py-0 text-[11px] text-muted-foreground" data-testid="disabled-badge">Disabled</Badge>
                      </div>
                      <div class="truncate text-xs text-muted-foreground">{{ user.email }}</div>
                    </div>
                  </div>
                </TableCell>
                <TableCell>
                  <Select
                    :model-value="user.workspaceRole"
                    :disabled="busyId === user.id"
                    @update:model-value="(v) => onRoleChange(user, v)"
                  >
                    <SelectTrigger size="sm" class="w-[6.5rem] sm:w-32" :aria-label="`Workspace role of ${user.displayName}`" data-testid="role-select">
                      <SelectValue />
                    </SelectTrigger>
                    <SelectContent>
                      <SelectItem value="Member">Member</SelectItem>
                      <SelectItem value="Admin">Admin</SelectItem>
                    </SelectContent>
                  </Select>
                </TableCell>
                <TableCell class="hidden whitespace-normal text-sm md:table-cell">
                  <span
                    v-if="user.workspaceRole === 'Admin' || user.boards.length === 0"
                    class="text-muted-foreground"
                  >{{ boardsLabel(user) }}</span>
                  <span v-else class="sr-only">{{ boardsLabel(user) }}</span>
                  <ul v-if="user.workspaceRole !== 'Admin' && user.boards.length" class="flex flex-wrap gap-1.5" aria-hidden="true">
                    <li
                      v-for="b in user.boards"
                      :key="b.id"
                      class="inline-flex h-6 items-center gap-1.5 rounded-full bg-muted pr-2.5 pl-0.5 text-xs"
                    >
                      <BoardMark v-if="prefixOf(b.id)" :prefix="prefixOf(b.id)!" class="size-5 rounded-full text-[9px]" />
                      <span v-else class="w-1.5" />
                      <span class="font-medium">{{ b.name }}</span>
                      <span v-if="b.role === 'Admin'" class="text-muted-foreground">admin</span>
                    </li>
                  </ul>
                </TableCell>
                <TableCell class="pr-3 text-right sm:pr-4">
                  <DropdownMenu v-if="!isSelf(user)">
                    <DropdownMenuTrigger as-child>
                      <Button
                        variant="ghost"
                        size="icon"
                        class="size-8"
                        :disabled="busyId === user.id"
                        :aria-label="`Actions for ${user.displayName}`"
                        data-testid="user-actions"
                      >
                        <Ellipsis class="size-4" />
                      </Button>
                    </DropdownMenuTrigger>
                    <DropdownMenuContent align="end">
                      <DropdownMenuItem v-if="user.isDisabled" data-testid="enable-user" @select="enable(user)">
                        <CircleCheck class="size-4" /> Enable
                      </DropdownMenuItem>
                      <DropdownMenuItem v-if="user.isDisabled" variant="destructive" data-testid="erase-user" @select="askErase(user)">
                        <UserX class="size-4" /> Erase personal data
                      </DropdownMenuItem>
                      <DropdownMenuItem
                        v-if="!user.isDisabled"
                        variant="destructive"
                        data-testid="disable-user"
                        @select="askDisable(user)"
                      >
                        <Ban class="size-4" /> Disable
                      </DropdownMenuItem>
                    </DropdownMenuContent>
                  </DropdownMenu>
                </TableCell>
              </TableRow>
            </TableBody>
          </Table>
        </div>
      </section>
    </div>

    <InviteUserDialog v-model:open="inviteOpen" :invite="changing" :invites="invites" @saved="reload" @change="openInvite" />

    <DisableUserDialog
      v-model:open="confirmDisableOpen"
      :user="disableTarget"
      :invites="invites"
      :invites-state="invitesState"
      @confirm="disable"
    />

    <EraseUserDialog v-model:open="eraseOpen" :user="eraseTarget" @erased="onErased" @stale="load" />

    <AlertDialog v-model:open="confirmSelfDemote">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle class="flex items-center gap-2"><ShieldOff class="size-4" /> Stop being an admin?</AlertDialogTitle>
          <AlertDialogDescription>
            You lose access to user management, workspace settings and boards you aren't a member of. Another admin
            has to make you an admin again.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="confirm-self-demote" @click="demoteSelf">Make me a Member</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </SettingsLayout>
</template>
