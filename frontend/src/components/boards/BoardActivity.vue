<script setup lang="ts">
import { computed, nextTick, ref } from "vue";
import { useRoute, useRouter } from "vue-router";
import { useInfiniteQuery, useQuery } from "@tanstack/vue-query";
import { useDebounceFn } from "@vueuse/core";
import { History, Loader2, SearchX, Trash2 } from "@lucide/vue";
import ActivityFilterBar from "@/components/boards/ActivityFilterBar.vue";
import ActivityLines from "@/components/boards/ActivityLines.vue";
import DeletionRows from "@/components/boards/DeletionRows.vue";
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
import { NO_ACTIVITY_FILTERS, activityViewToQuery, parseActivityView, type ActivityView } from "@/lib/activityFilters";
import { toApiError } from "@/lib/apiError";
import { DELETED_KINDS, deletionName, describeRestored, isNameTaken, lostForGood } from "@/lib/deletions";
import { queryClient } from "@/lib/queryClient";
import { activityKey, activityPeopleQuery, activityQuery, type ActivityFilters } from "@/services/activity";
import { CUSTOM_FIELD_MAX_NAME } from "@/services/boards";
import { deletionService, deletionsKey, deletionsQuery, type DeletedKind, type Deletion } from "@/services/deletions";
import { TEMPLATE_MAX_NAME } from "@/services/descriptionTemplates";
import { LABEL_MAX_NAME } from "@/services/labels";

/**
 * The board's Activity page, for Board Admins: everything that happened on it (#232), and with Only deletions what was
 * deleted in the last 30 days, to restore it or to delete it for good (#231).
 */
const props = defineProps<{ boardId: string; prefix: string }>();
const emit = defineEmits<{ restored: [] }>();
const toast = useAppToast();
const route = useRoute();
const router = useRouter();

/** A choice not yet in the address (`router.replace` is asynchronous): a second one builds on it. */
const requested = ref<ActivityView | null>(null);
const view = computed(() => requested.value ?? parseActivityView(route.query, props.prefix));
function setView(next: ActivityView) {
  requested.value = next;
  void router.replace({ query: activityViewToQuery(next, route.query) }).finally(() => {
    if (requested.value === next) requested.value = null;
  });
}
const filters = computed<ActivityFilters>(() => ({ person: view.value.person, ticket: view.value.ticket, kind: view.value.kind }));
const filtered = computed(() => Object.values(filters.value).some(Boolean));

const lines = useInfiniteQuery(computed(() => ({ ...activityQuery(props.boardId, filters.value), enabled: !view.value.deleted })), queryClient);
const deletions = useInfiniteQuery(computed(() => ({ ...deletionsQuery(props.boardId, filters.value), enabled: view.value.deleted })), queryClient);
const people = useQuery(computed(() => activityPeopleQuery(props.boardId)), queryClient);
const shownLines = computed(() => lines.data.value?.pages.flat());
const shownDeletions = computed(() => deletions.data.value?.pages.flat());

/** The list that is shown. */
const list = computed(() => {
  const [query, rows] = view.value.deleted ? [deletions, shownDeletions] : [lines, shownLines];
  return {
    count: rows.value?.length,
    failed: query.error.value ? toApiError(query.error.value).message : null,
    /** Still the lines of the filter before this one. */
    stale: query.isPlaceholderData.value,
    more: query.hasNextPage.value,
    fetching: query.isFetching.value,
    fetchingMore: query.isFetchingNextPage.value,
  };
});
const retry = () => (view.value.deleted ? deletions.refetch() : lines.refetch());

/** For the keyboard: a button that goes away (restored, no older page) leaves the focus nowhere. Go on at this line. */
const root = ref<HTMLElement | null>(null);
const rowsShown = () => [...(root.value?.querySelectorAll("li") ?? [])];
function keepFocus(line: HTMLElement | undefined) {
  if (document.activeElement && document.activeElement !== document.body) return;
  line?.setAttribute("tabindex", "-1");
  (line ?? root.value)?.focus({ preventScroll: true }); // it is where the button was, or the reader scrolled away meanwhile
}
const lineOf = (row: Deletion) => root.value?.querySelector(`[data-deletion="${row.id}"]`)?.closest("li") ?? null;
/** The line of the last one restored or removed, or asked about, and where it was in the list. */
let last: { line: HTMLElement | null; place: number } = { line: null, place: 0 };
function remember(row: Deletion) {
  const line = lineOf(row);
  last = { line, place: line ? rowsShown().indexOf(line) : 0 };
}
const goOn = () => keepFocus(last.line?.isConnected ? last.line : (rowsShown()[last.place] ?? rowsShown().at(-1)));
/** A dialog gives the focus back to the button that opened it, after its animation: that can be gone by then. */
function onDialogClosed(event: Event, row: Deletion | null) {
  if (row && lineOf(row)) return;
  event.preventDefault();
  setTimeout(goOn); // now the focus is still in the dialog, which goes away right after this
}

async function showOlder() {
  if (list.value.fetching) return;
  const shown = list.value.count ?? 0;
  await (view.value.deleted ? deletions.fetchNextPage() : lines.fetchNextPage());
  await nextTick();
  keepFocus(rowsShown()[shown]);
}
const empty = computed(() => {
  if (filtered.value) return { icon: SearchX, title: "Nothing found", description: "Nothing on this board matches these filters." };
  return view.value.deleted
    ? { icon: Trash2, title: "Nothing deleted", description: "What someone deletes on this board stays here for 30 days, so a Board Admin can restore it." }
    : { icon: History, title: "Nothing happened yet", description: "Every change on this board shows here: who did what, and when." };
});

const refresh = () => Promise.all([
  queryClient.invalidateQueries({ queryKey: activityKey(props.boardId) }),
  queryClient.invalidateQueries({ queryKey: deletionsKey(props.boardId) }),
]);
// Someone else works on the board while this is open. A few changes at once are read once.
const refreshSoon = useDebounceFn(refresh, 500, { maxWait: 3000 });
useLiveBoard(computed(() => props.boardId), {
  ticketChanged: refreshSoon, ticketDeleted: refreshSoon, boardChanged: refreshSoon, reconnected: refreshSoon, accessLost: () => {},
});

/** Ids with a restore or removal running. */
const busy = ref(new Set<string>());
async function run(row: Deletion, action: () => Promise<void>, onError: (error: ReturnType<typeof toApiError>) => void) {
  if (busy.value.has(row.id)) return;
  busy.value.add(row.id);
  remember(row);
  try {
    await action();
  } catch (err) {
    busy.value.delete(row.id);
    onError(toApiError(err));
  }
  await refresh(); // also when someone else was first
  busy.value.delete(row.id); // not before that: until then its button is still there
  await nextTick();
  goOn();
}

/** A label, field or template whose name was given out again meanwhile: ask for another one. */
const MAX_NAME: Partial<Record<DeletedKind, number>> = { Label: LABEL_MAX_NAME, Field: CUSTOM_FIELD_MAX_NAME, Template: TEMPLATE_MAX_NAME };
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
  if (busy.value.has(row.id)) return;
  remember(row);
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
  <div ref="root" class="flex min-h-full flex-col gap-4 outline-none" tabindex="-1" data-testid="activity">
    <ActivityFilterBar :view="view" :people="people.data.value ?? []" :prefix="prefix" @change="setView" />
    <ErrorState v-if="list.failed && list.count === undefined" :message="list.failed" @retry="retry()" />
    <!-- Also while another filter loads after an empty one: "nothing" would be about the one before it. -->
    <div v-else-if="list.count === undefined || (!list.count && list.stale)" class="list-card max-w-5xl" aria-busy="true">
      <div v-for="i in 5" :key="i" class="flex flex-col gap-2 px-4 py-3.5">
        <Skeleton class="h-4 w-2/3" />
        <Skeleton class="h-3 w-48" />
      </div>
    </div>
    <EmptyState v-else-if="!list.count" v-bind="empty">
      <Button v-if="filtered" variant="outline" data-testid="activity-clear-empty" @click="setView({ ...NO_ACTIVITY_FILTERS, deleted: view.deleted })">Clear filters</Button>
    </EmptyState>
    <div v-else :class="['flex max-w-5xl flex-col gap-4 transition-opacity', list.stale && 'opacity-60']" :aria-busy="list.stale">
      <p v-if="list.failed" role="alert" class="text-sm text-destructive">
        {{ list.failed }} <button class="underline" @click="retry()">Try again</button>
      </p>
      <template v-if="view.deleted">
        <p class="text-sm text-pretty text-muted-foreground">Restore puts something back as it was. After 30 days it is deleted for good.</p>
        <DeletionRows :rows="shownDeletions ?? []" :busy="busy" @restore="(row) => restore(row)" @remove="askRemove" />
      </template>
      <ActivityLines v-else :lines="shownLines ?? []" :prefix="prefix" :busy="busy" @restore="(row) => restore(row)" />
      <Button v-if="list.more" variant="outline" class="self-center aria-disabled:opacity-50" :aria-disabled="list.fetching" data-testid="activity-more" @click="showOlder()">
        <Loader2 v-if="list.fetchingMore" class="size-4 animate-spin" />
        Show older
      </Button>
    </div>

    <Dialog v-model:open="renameOpen">
      <DialogContent class="sm:max-w-md" data-testid="restore-name-dialog" @close-auto-focus="onDialogClosed($event, renaming)">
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
              :maxlength="renaming ? MAX_NAME[renaming.kind] : undefined"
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
      <AlertDialogContent @close-auto-focus="onDialogClosed($event, removing)">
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
