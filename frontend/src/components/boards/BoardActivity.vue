<script setup lang="ts">
import { computed, ref } from "vue";
import { useInfiniteQuery } from "@tanstack/vue-query";
import { FileText, LayoutTemplate, Loader2, MessageSquare, Paperclip, Repeat, SlidersHorizontal, Tag, Trash2, Undo2 } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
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
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Skeleton } from "@/components/ui/skeleton";
import { useAppToast } from "@/composables/useAppToast";
import { useLiveBoard } from "@/composables/useLiveBoard";
import { toApiError } from "@/lib/apiError";
import { DELETED_KINDS, deletionName, deletionTimeLeft, describeDeletion, describeRestored, isNameTaken, lostForGood } from "@/lib/deletions";
import { queryClient } from "@/lib/queryClient";
import { fullDateTime, relativeTime } from "@/lib/relativeTime";
import { deletionService, deletionsKey, deletionsQuery, type DeletedKind, type Deletion } from "@/services/deletions";

/** The board's Activity tab (#231): what was deleted in the last 30 days, to restore it or to delete it for good. */
const props = defineProps<{ boardId: string }>();
const emit = defineEmits<{ restored: [] }>();
const toast = useAppToast();

const ICONS: Record<DeletedKind, typeof Tag> = {
  Ticket: FileText, Comment: MessageSquare, Attachment: Paperclip, Label: Tag, Field: SlidersHorizontal, RecurringTicket: Repeat, Template: LayoutTemplate,
};

const query = useInfiniteQuery(deletionsQuery(props.boardId), queryClient);
const rows = computed(() => query.data.value?.pages.flat());
const failed = computed(() => (query.error.value ? toApiError(query.error.value).message : null));
const refresh = () => queryClient.invalidateQueries({ queryKey: deletionsKey(props.boardId) });
// Someone else deletes or restores something while this is open.
useLiveBoard(computed(() => props.boardId), {
  ticketChanged: refresh, ticketDeleted: refresh, boardChanged: refresh, reconnected: refresh, accessLost: () => {},
});

/** Ids with a restore or removal running. */
const busy = ref(new Set<string>());
async function run(row: Deletion, action: () => Promise<void>, onError: (error: ReturnType<typeof toApiError>) => void) {
  if (busy.value.has(row.id)) return;
  busy.value.add(row.id);
  try {
    await action();
  } catch (err) {
    onError(toApiError(err));
  } finally {
    busy.value.delete(row.id);
    void refresh(); // also when someone else was first
  }
}

/** A label, field or template whose name was given out again meanwhile: ask for another one. */
const renaming = ref<Deletion | null>(null);
const renameOpen = ref(false);
const newName = ref("");
const renameError = ref<string | null>(null);

const restore = (row: Deletion, name?: string) =>
  run(row, async () => {
    const restored = await deletionService.restore(props.boardId, row.id, name);
    renameOpen.value = false;
    toast.success(describeRestored(row, restored));
    emit("restored");
  }, (error) => {
    const refused = isNameTaken(error.code) || error.fieldErrors.name;
    if (!refused) {
      renameOpen.value = false;
      toast.error(error.message);
    } else if (name === undefined) {
      renaming.value = row;
      newName.value = row.name;
      renameError.value = null;
      renameOpen.value = true;
    } else renameError.value = error.fieldErrors.name?.[0] ?? error.message;
  });
function submitName() {
  if (!renaming.value) return;
  if (!newName.value.trim()) renameError.value = "Give it a name.";
  else void restore(renaming.value, newName.value);
}

/** Kept after the dialog closes: its button closes it before its click runs. */
const removing = ref<Deletion | null>(null);
const confirmOpen = ref(false);
function askRemove(row: Deletion) {
  removing.value = row;
  confirmOpen.value = true;
}
const remove = (row: Deletion) =>
  run(row, async () => {
    await deletionService.remove(props.boardId, row.id);
    toast.success("Deleted for good");
  }, (error) => toast.error(error.message));
</script>

<template>
  <!-- The list keeps to the page width; an empty state is centred in the whole tab (#180). -->
  <div :class="['flex min-h-full flex-col gap-3', rows?.length !== 0 && 'max-w-5xl']" data-testid="activity">
    <ErrorState v-if="failed && !rows" :message="failed" @retry="query.refetch()" />
    <div v-else-if="!rows" class="list-card" aria-busy="true">
      <div v-for="i in 3" :key="i" class="flex flex-col gap-2 px-4 py-3.5">
        <Skeleton class="h-4 w-2/3" />
        <Skeleton class="h-3 w-48" />
      </div>
    </div>
    <EmptyState
      v-else-if="!rows.length"
      :icon="Trash2"
      title="Nothing deleted"
      description="What someone deletes on this board stays here for 30 days, so a Board Admin can restore it."
    />
    <template v-else>
      <div class="flex flex-col gap-1">
        <h3 class="font-display text-[1.0625rem] font-semibold tracking-tight">Deleted</h3>
        <p class="text-sm text-pretty text-muted-foreground">Restore puts something back as it was. After 30 days it is deleted for good. Only Board Admins see this.</p>
      </div>
      <p v-if="failed" role="alert" class="text-sm text-destructive">
        {{ failed }} <button class="underline" @click="query.refetch()">Try again</button>
      </p>
      <ul class="list-card">
        <li
          v-for="row in rows"
          :key="row.id"
          class="flex flex-col gap-2 px-4 py-3 text-sm sm:flex-row sm:items-center sm:gap-4"
          :data-testid="`deletion-${row.kind}`"
        >
          <div class="flex min-w-0 flex-1 items-start gap-3">
            <component :is="ICONS[row.kind] ?? Trash2" class="mt-0.5 size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
            <div class="min-w-0 flex-1">
              <p class="line-clamp-2 font-medium wrap-anywhere">
                <span v-if="row.kind === 'Ticket'" class="mr-2 font-mono text-[11px] font-normal tracking-tight text-muted-foreground">{{ row.ticketKey }}</span>{{ row.name || "(no text)" }}
              </p>
              <p class="mt-0.5 text-xs text-muted-foreground">
                {{ describeDeletion(row) }} · deleted by {{ row.deletedBy.displayName }}
                <time :datetime="row.deletedAt" :title="fullDateTime(row.deletedAt)">{{ relativeTime(row.deletedAt) }}</time>
              </p>
              <p v-if="row.ticketDeleted" class="mt-0.5 text-xs text-muted-foreground" data-testid="deletion-ticket-first">
                {{ row.ticketKey }} is deleted too. Restore that first.
              </p>
            </div>
          </div>
          <div class="flex items-center gap-1 max-sm:pl-7">
            <span class="w-24 text-xs whitespace-nowrap text-muted-foreground tabular-nums max-sm:mr-auto sm:text-right" :title="`Deleted for good on ${fullDateTime(row.goneAt)}`">
              {{ deletionTimeLeft(row.goneAt) }}
            </span>
            <Button
              variant="ghost"
              size="sm"
              :disabled="busy.has(row.id) || row.ticketDeleted"
              :aria-label="`Restore ${deletionName(row)}`"
              data-testid="deletion-restore"
              @click="restore(row)"
            >
              <Loader2 v-if="busy.has(row.id)" class="size-4 animate-spin" />
              <Undo2 v-else class="size-4" />
              Restore
            </Button>
            <Button
              variant="ghost"
              size="icon-sm"
              class="text-muted-foreground hover:bg-destructive/10 hover:text-destructive"
              :disabled="busy.has(row.id)"
              :aria-label="`Delete ${deletionName(row)} for good`"
              data-testid="deletion-remove"
              @click="askRemove(row)"
            >
              <Trash2 class="size-4" />
            </Button>
          </div>
        </li>
      </ul>
      <Button
        v-if="query.hasNextPage.value"
        variant="outline"
        class="self-center"
        :disabled="query.isFetching.value"
        data-testid="deletions-more"
        @click="query.fetchNextPage()"
      >
        <Loader2 v-if="query.isFetchingNextPage.value" class="size-4 animate-spin" />
        Show older
      </Button>
    </template>

    <Dialog v-model:open="renameOpen">
      <DialogContent class="sm:max-w-md" data-testid="restore-name-dialog">
        <DialogHeader>
          <DialogTitle>Restore it under another name</DialogTitle>
          <DialogDescription>
            This board has a new {{ renaming && DELETED_KINDS[renaming.kind].toLowerCase() }} called {{ renaming?.name }}. Choose another name for the one you restore.
          </DialogDescription>
        </DialogHeader>
        <form class="flex flex-col gap-5" novalidate @submit.prevent="submitName">
          <div class="flex flex-col gap-1.5">
            <Label for="restore-name">Name</Label>
            <Input
              id="restore-name"
              v-model="newName"
              autocomplete="off"
              :aria-invalid="!!renameError"
              :aria-describedby="renameError ? 'restore-name-error' : undefined"
              data-testid="restore-name"
              @input="renameError = null"
            />
            <p v-if="renameError" id="restore-name-error" role="alert" class="text-xs text-destructive">{{ renameError }}</p>
          </div>
          <DialogFooter>
            <Button type="button" variant="outline" @click="renameOpen = false">Cancel</Button>
            <Button type="submit" variant="highlight" :disabled="!!renaming && busy.has(renaming.id)" data-testid="restore-name-submit">
              <Loader2 v-if="renaming && busy.has(renaming.id)" class="size-4 animate-spin" />
              Restore
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ removing && deletionName(removing) }} for good?</AlertDialogTitle>
          <AlertDialogDescription>{{ removing && lostForGood(removing.kind) }} This can't be undone.</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction
            class="bg-destructive text-white hover:bg-destructive/90"
            data-testid="deletion-remove-confirm"
            @click="removing && remove(removing)"
          >
            Delete for good
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </div>
</template>
