<script setup lang="ts">
import { ref } from "vue";
import { Ellipsis, MailX, Pencil, Send } from "@lucide/vue";
import BoardMark from "@/components/common/BoardMark.vue";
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
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Tooltip, TooltipContent, TooltipTrigger } from "@/components/ui/tooltip";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { inviteTimeLeft, isExpired } from "@/lib/inviteTime";
import { fullDateTime } from "@/lib/relativeTime";
import { inviteService, type OpenInvite } from "@/services/invites";
import { useWorkspaceStore } from "@/stores/workspace";

/** Settings → Users: who still has to accept (#199). Only shown when there is someone. */
const invites = defineModel<OpenInvite[]>({ required: true });
const emit = defineEmits<{ change: [invite: OpenInvite]; stale: [] }>();

const toast = useAppToast();
const workspace = useWorkspaceStore();
const busyId = ref<string | null>(null);
/** Apart from the open flag: AlertDialogAction closes the dialog before its click handler runs. */
const target = ref<OpenInvite | null>(null);
const confirmOpen = ref(false);

const { execute: run, error } = useApiCall(
  async (invite: OpenInvite, action: () => Promise<OpenInvite | null>) => {
    busyId.value = invite.id;
    try {
      return await action();
    } finally {
      busyId.value = null;
    }
  },
  { errorToast: true },
);
/** Accepted or withdrawn in the meantime: the list is out of date. */
const refreshIfGone = () => error.value?.code === "INVITE_NOT_FOUND" && emit("stale");

async function resend(invite: OpenInvite) {
  const updated = await run(invite, () => inviteService.resend(invite.id));
  if (!updated) return refreshIfGone();
  invites.value = invites.value.map((i) => (i.id === updated.id ? updated : i));
  toast.success(`New invitation sent to ${updated.email}`);
}

async function withdraw() {
  const invite = target.value;
  confirmOpen.value = false;
  if (!invite) return;
  const done = await run(invite, async () => {
    await inviteService.withdraw(invite.id);
    return null;
  });
  if (done === undefined) return refreshIfGone();
  invites.value = invites.value.filter((i) => i.id !== invite.id);
  toast.success(`Invitation for ${invite.email} withdrawn`);
}

function askWithdraw(invite: OpenInvite) {
  target.value = invite;
  confirmOpen.value = true;
}

const prefixOf = (boardId: string) => workspace.allBoards.find((b) => b.id === boardId)?.prefix ?? null;
</script>

<template>
  <section class="flex flex-col gap-5" data-testid="open-invites">
    <div class="flex flex-col gap-1">
      <h3 class="font-display text-[1.0625rem] font-semibold tracking-tight">
        Invitations
        <span class="count-pill ml-1.5 align-[0.15em] font-sans">{{ invites.length }}</span>
      </h3>
      <p class="max-w-2xl text-sm text-muted-foreground">People who still have to accept. An invitation works for 7 days. One nobody accepted is removed 30 days after that.</p>
    </div>

    <div class="list-card">
      <Table>
        <TableHeader class="bg-muted/40">
          <TableRow class="hover:bg-transparent">
            <TableHead class="pl-4 sm:pl-5 md:w-2/5">Email</TableHead>
            <TableHead class="hidden md:table-cell">Gets</TableHead>
            <TableHead class="w-32 sm:w-36">Time left</TableHead>
            <TableHead class="w-12 pr-3 sm:w-14 sm:pr-4"><span class="sr-only">Actions</span></TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          <TableRow v-for="invite in invites" :key="invite.id" :data-testid="`invite-row-${invite.email}`">
            <TableCell class="max-w-0 min-w-32 truncate pl-4 font-medium sm:min-w-48 sm:pl-5" :title="invite.email">{{ invite.email }}</TableCell>
            <TableCell class="hidden whitespace-normal text-sm md:table-cell">
              <span v-if="invite.workspaceRole === 'Admin'">Workspace Admin</span>
              <span v-else-if="!invite.boards.length" class="text-muted-foreground">No boards</span>
              <ul v-else class="flex flex-wrap gap-1.5">
                <li
                  v-for="b in invite.boards"
                  :key="b.boardId"
                  class="inline-flex h-6 max-w-full items-center gap-1.5 rounded-full bg-muted pr-2.5 pl-0.5 text-xs"
                >
                  <BoardMark v-if="prefixOf(b.boardId)" :prefix="prefixOf(b.boardId)!" class="size-5 rounded-full text-[9px]" />
                  <span v-else class="w-1.5" />
                  <span class="truncate font-medium">{{ b.name }}</span>
                  <span v-if="b.role === 'Admin'" class="text-muted-foreground">admin</span>
                </li>
              </ul>
            </TableCell>
            <TableCell>
              <Tooltip>
                <TooltipTrigger
                  class="cursor-default rounded-sm text-sm focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
                  :class="isExpired(invite.expiresAt) ? 'font-medium text-destructive' : ''"
                  data-testid="invite-time"
                >{{ inviteTimeLeft(invite.expiresAt) }}</TooltipTrigger>
                <TooltipContent>
                  Sent by {{ invite.invitedBy }} on {{ fullDateTime(invite.invitedAt) }}<br />
                  {{ isExpired(invite.expiresAt) ? "Expired" : "Works until" }} {{ fullDateTime(invite.expiresAt) }}
                </TooltipContent>
              </Tooltip>
            </TableCell>
            <TableCell class="pr-3 text-right sm:pr-4">
              <DropdownMenu>
                <DropdownMenuTrigger as-child>
                  <Button variant="ghost" size="icon" class="size-8" :disabled="busyId === invite.id" :aria-label="`Actions for ${invite.email}`" data-testid="invite-actions">
                    <Ellipsis class="size-4" />
                  </Button>
                </DropdownMenuTrigger>
                <DropdownMenuContent align="end">
                  <DropdownMenuItem data-testid="invite-change" @select="emit('change', invite)"><Pencil class="size-4" /> Change role and boards</DropdownMenuItem>
                  <DropdownMenuItem data-testid="invite-resend" @select="resend(invite)"><Send class="size-4" /> Send again</DropdownMenuItem>
                  <DropdownMenuItem variant="destructive" data-testid="invite-withdraw" @select="askWithdraw(invite)"><MailX class="size-4" /> Withdraw</DropdownMenuItem>
                </DropdownMenuContent>
              </DropdownMenu>
            </TableCell>
          </TableRow>
        </TableBody>
      </Table>
    </div>

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Withdraw this invitation?</AlertDialogTitle>
          <AlertDialogDescription>The link {{ target?.email }} got stops working at once. You can invite them again later.</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction class="bg-destructive text-white hover:bg-destructive/90" data-testid="confirm-withdraw" @click="withdraw">Withdraw</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </section>
</template>
