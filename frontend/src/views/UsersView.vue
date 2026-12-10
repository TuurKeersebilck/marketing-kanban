<script setup lang="ts">
import { onMounted, ref } from "vue";
import { useRouter } from "vue-router";
import { Ban, CircleCheck, Ellipsis, ShieldOff, UserPlus, Users } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import InviteUserDialog from "@/components/settings/InviteUserDialog.vue";
import SettingsTabs from "@/components/settings/SettingsTabs.vue";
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

onMounted(() => {
  if (auth.can("WorkspaceManageUsers")) void load();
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
}

async function disable() {
  const user = disableTarget.value;
  confirmDisableOpen.value = false;
  if (!user) return;
  const updated = await run(user, () => userService.disable(user.id));
  if (updated) {
    replace(updated);
    toast.success(`${updated.displayName} is disabled`);
  }
}

async function enable(user: WorkspaceUser) {
  const updated = await run(user, () => userService.enable(user.id));
  if (updated) {
    replace(updated);
    toast.success(`${updated.displayName} can sign in again`);
  }
}

function boardsLabel(user: WorkspaceUser) {
  if (user.workspaceRole === "Admin") return "All boards";
  if (user.boards.length === 0) return "No boards";
  return user.boards.map((b) => (b.role === "Admin" ? `${b.name} (admin)` : b.name)).join(", ");
}
</script>

<template>
  <div class="mx-auto flex w-full max-w-5xl flex-col gap-6 p-4 sm:p-6">
    <SettingsTabs />

    <EmptyState
      v-if="!auth.can('WorkspaceManageUsers')"
      :icon="Users"
      title="No access"
      description="Only Workspace Admins can manage users."
    />

    <template v-else>
      <div class="flex items-center justify-between gap-4">
        <p class="text-sm text-muted-foreground">
          Everyone who can sign in. Disabled people can't sign in and get no email, but stay on their tickets.
        </p>
        <Button class="shrink-0" data-testid="invite-user" @click="inviteOpen = true">
          <UserPlus class="size-4" />
          Invite
        </Button>
      </div>

      <LoadingState v-if="loading && !loaded" :rows="4" label="Loading users" />
      <ErrorState v-else-if="error && !loaded" :message="error.message" @retry="load" />

      <div v-else class="rounded-xl border">
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Person</TableHead>
              <TableHead class="w-36">Workspace role</TableHead>
              <TableHead class="hidden md:table-cell">Boards</TableHead>
              <TableHead class="w-12"><span class="sr-only">Actions</span></TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            <TableRow
              v-for="user in users"
              :key="user.id"
              :class="user.isDisabled ? 'text-muted-foreground' : ''"
              :data-testid="`user-row-${user.email}`"
            >
              <TableCell class="max-w-0 min-w-40">
                <div class="flex items-center gap-2">
                  <span class="truncate font-medium">{{ user.displayName }}</span>
                  <Badge v-if="isSelf(user)" variant="secondary">You</Badge>
                  <Badge v-if="user.isDisabled" variant="outline" data-testid="disabled-badge">Disabled</Badge>
                </div>
                <div class="truncate text-xs text-muted-foreground">{{ user.email }}</div>
              </TableCell>
              <TableCell>
                <Select
                  :model-value="user.workspaceRole"
                  :disabled="busyId === user.id"
                  @update:model-value="(v) => onRoleChange(user, v)"
                >
                  <SelectTrigger size="sm" class="w-32" :aria-label="`Workspace role of ${user.displayName}`" data-testid="role-select">
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value="Member">Member</SelectItem>
                    <SelectItem value="Admin">Admin</SelectItem>
                  </SelectContent>
                </Select>
              </TableCell>
              <TableCell class="hidden max-w-xs whitespace-normal text-sm md:table-cell">
                <span :class="user.workspaceRole === 'Admin' || user.boards.length === 0 ? 'text-muted-foreground' : ''">
                  {{ boardsLabel(user) }}
                </span>
              </TableCell>
              <TableCell class="text-right">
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
                    <DropdownMenuItem
                      v-else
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
    </template>

    <InviteUserDialog v-model:open="inviteOpen" />

    <AlertDialog v-model:open="confirmDisableOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Disable {{ disableTarget?.displayName }}?</AlertDialogTitle>
          <AlertDialogDescription>
            They are signed out everywhere, can't sign in and get no more email. Their tickets keep showing them as
            assignee. You can enable them again later.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction
            class="bg-destructive text-white hover:bg-destructive/90"
            data-testid="confirm-disable"
            @click="disable"
          >
            Disable
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>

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
  </div>
</template>
