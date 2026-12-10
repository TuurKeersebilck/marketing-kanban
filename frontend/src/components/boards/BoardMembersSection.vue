<script setup lang="ts">
import { onMounted, ref } from "vue";
import { UserMinus, UserPlus } from "@lucide/vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import AddBoardMemberDialog from "@/components/boards/AddBoardMemberDialog.vue";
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
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { useAuthStore } from "@/stores/auth";
import { boardMemberService, type BoardMember } from "@/services/boards";
import type { InviteResult } from "@/services/invites";
import type { BoardRole } from "@/services/users";

const props = defineProps<{ boardId: string; boardName: string }>();
/** The signed-in user changed their own membership: their rights on this board may be gone. */
const emit = defineEmits<{ selfChanged: [] }>();

const auth = useAuthStore();
const toast = useAppToast();
const members = ref<BoardMember[]>([]);
const loaded = ref(false);
const addOpen = ref(false);
const busyId = ref<string | null>(null);
/**
 * Waiting for confirmation: removing someone, or stepping down yourself. Kept apart from the open
 * flags because AlertDialogAction closes the dialog before its click handler runs.
 */
const removeTarget = ref<BoardMember | null>(null);
const confirmRemoveOpen = ref(false);
const confirmStepDownOpen = ref(false);

const { execute: fetchMembers, loading, error } = useApiCall(() => boardMemberService.list(props.boardId));

async function load() {
  const result = await fetchMembers();
  if (result) {
    members.value = result;
    loaded.value = true;
  }
}
onMounted(load);

const isSelf = (m: BoardMember) => m.userId === auth.user?.id;

/** One row at a time, errors (LAST_BOARD_ADMIN) as a toast. Null means done, nothing to show. */
const { execute: run } = useApiCall(
  async (member: BoardMember, action: () => Promise<BoardMember | null>) => {
    busyId.value = member.userId;
    try {
      return await action();
    } finally {
      busyId.value = null;
    }
  },
  { errorToast: true },
);

async function onRoleChange(member: BoardMember, value: unknown) {
  const role = value as BoardRole;
  if (role === member.role) return;
  if (isSelf(member) && role === "Member") {
    confirmStepDownOpen.value = true;
    return;
  }
  await changeRole(member, role);
}

async function changeRole(member: BoardMember, role: BoardRole) {
  const updated = await run(member, () => boardMemberService.changeRole(props.boardId, member.userId, role));
  if (!updated) return;
  members.value = members.value.map((m) => (m.userId === updated.userId ? updated : m));
  toast.success(`${updated.displayName} is now ${role === "Admin" ? "a Board Admin" : "a Board Member"}`);
  if (isSelf(updated)) emit("selfChanged");
}

async function stepDown() {
  const self = members.value.find(isSelf);
  confirmStepDownOpen.value = false;
  if (self) await changeRole(self, "Member");
}

function askRemove(member: BoardMember) {
  removeTarget.value = member;
  confirmRemoveOpen.value = true;
}

async function remove() {
  const member = removeTarget.value;
  confirmRemoveOpen.value = false;
  if (!member) return;
  const done = await run(member, async () => {
    await boardMemberService.remove(props.boardId, member.userId);
    return null;
  });
  if (done === undefined) return;
  members.value = members.value.filter((m) => m.userId !== member.userId);
  toast.success(isSelf(member) ? `You left ${props.boardName}` : `${member.displayName} was removed from ${props.boardName}`);
  if (isSelf(member)) emit("selfChanged");
}

function onAdded(result: InviteResult) {
  if (result.outcome === "AddedToBoard") void load();
}
</script>

<template>
  <section class="rounded-xl border bg-card p-5" data-testid="board-members">
    <div class="mb-4 flex items-center justify-between gap-4">
      <div>
        <h2 class="font-medium">Members</h2>
        <p class="text-sm text-muted-foreground">Workspace Admins can open and manage every board without being listed.</p>
      </div>
      <Button size="sm" class="shrink-0" data-testid="add-member" @click="addOpen = true">
        <UserPlus class="size-4" /> Add
      </Button>
    </div>

    <LoadingState v-if="loading && !loaded" :rows="3" label="Loading members" />
    <ErrorState v-else-if="error && !loaded" :message="error.message" @retry="load" />
    <p v-else-if="members.length === 0" class="text-sm text-muted-foreground">Nobody is on this board yet.</p>
    <Table v-else>
      <TableHeader>
        <TableRow>
          <TableHead>Person</TableHead>
          <TableHead class="w-40">Role</TableHead>
          <TableHead class="w-12"><span class="sr-only">Actions</span></TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        <TableRow
          v-for="member in members"
          :key="member.userId"
          :class="member.isDisabled ? 'text-muted-foreground' : ''"
          :data-testid="`member-row-${member.email}`"
        >
          <TableCell class="max-w-0 min-w-40">
            <div class="flex items-center gap-2">
              <span class="truncate font-medium">{{ member.displayName }}</span>
              <Badge v-if="isSelf(member)" variant="secondary">You</Badge>
              <Badge v-if="member.isDisabled" variant="outline">Disabled</Badge>
            </div>
            <div class="truncate text-xs text-muted-foreground">{{ member.email }}</div>
          </TableCell>
          <TableCell>
            <Select
              :model-value="member.role"
              :disabled="busyId === member.userId"
              @update:model-value="(v) => onRoleChange(member, v)"
            >
              <SelectTrigger size="sm" class="w-32" :aria-label="`Board role of ${member.displayName}`" data-testid="member-role">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                <SelectItem value="Member">Member</SelectItem>
                <SelectItem value="Admin">Admin</SelectItem>
              </SelectContent>
            </Select>
          </TableCell>
          <TableCell class="text-right">
            <Button
              variant="ghost"
              size="icon"
              class="size-8"
              :disabled="busyId === member.userId"
              :aria-label="isSelf(member) ? 'Leave this board' : `Remove ${member.displayName}`"
              data-testid="remove-member"
              @click="askRemove(member)"
            >
              <UserMinus class="size-4" />
            </Button>
          </TableCell>
        </TableRow>
      </TableBody>
    </Table>

    <AddBoardMemberDialog v-model:open="addOpen" :board-id="boardId" :board-name="boardName" @added="onAdded" />

    <AlertDialog v-model:open="confirmRemoveOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>
            {{ removeTarget && isSelf(removeTarget) ? `Leave ${boardName}?` : `Remove ${removeTarget?.displayName}?` }}
          </AlertDialogTitle>
          <AlertDialogDescription>
            {{ removeTarget && isSelf(removeTarget) ? "You lose" : "They lose" }} access to this board, unless
            {{ removeTarget && isSelf(removeTarget) ? "you are" : "they are" }} a Workspace Admin.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="confirm-remove-member" @click="remove">Remove</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>

    <AlertDialog v-model:open="confirmStepDownOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Step down as Board Admin?</AlertDialogTitle>
          <AlertDialogDescription>
            Unless you are a Workspace Admin, you can no longer change this board's settings or members until another
            Board Admin makes you admin again.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="confirm-step-down" @click="stepDown">Step down</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </section>
</template>
