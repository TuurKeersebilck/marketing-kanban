<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { Archive, ArrowLeft, ArrowRight, Loader2, Lock, SearchX, Trash2 } from "@lucide/vue";
import BoardMark from "@/components/common/BoardMark.vue";
import EmptyState from "@/components/common/EmptyState.vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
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
import { useBoard } from "@/composables/useBoard";
import { usePageTitle } from "@/composables/usePageTitle";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import BoardColumnsSection from "@/components/boards/BoardColumnsSection.vue";
import BoardAutoArchiveSection from "@/components/boards/BoardAutoArchiveSection.vue";
import BoardFieldsSection from "@/components/boards/BoardFieldsSection.vue";
import BoardLabelsSection from "@/components/boards/BoardLabelsSection.vue";
import BoardTemplatesSection from "@/components/boards/BoardTemplatesSection.vue";
import BoardMembersSection from "@/components/boards/BoardMembersSection.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { boardService, isValidPrefix, MAX_SUBTITLE_LENGTH } from "@/services/boards";

const route = useRoute();
const router = useRouter();
const toast = useAppToast();
const prefixParam = computed(() => String(route.params.prefix ?? ""));
const { board, loading, notFound, error, load, apply, can } = useBoard(prefixParam);
usePageTitle(computed(() => (board.value ? `${board.value.name} settings` : null)));

const name = ref("");
const prefix = ref("");
const subtitle = ref("");
const confirmArchive = ref(false);
const confirmDelete = ref(false);
/** What was typed in the delete dialog: the board's name, as GitHub asks for a repository's (#172). */
const typedName = ref("");
watch(confirmDelete, (open) => open && (typedName.value = ""));
/** As the server keeps them. */
const oneLine = (text: string) => text.trim().replace(/\s+/g, " ");
const typed = () => ({ name: name.value.trim(), prefix: prefix.value, subtitle: oneLine(subtitle.value) });
/** What the fields were filled with: one that still says that wasn't changed here. */
let filled = typed();
// Every answer brings the whole board, also one about a column: a field nobody touched follows it. Left as it was, the next
// save would put back what someone else has changed since. At once (sync): a save right behind it compares with the new board.
watch(board, (now, before) => {
  if (!now) return;
  const isOther = now.id !== before?.id;
  const shown = typed();
  const next = { name: now.name, prefix: now.prefix, subtitle: now.subtitle ?? "" };
  if (isOther || shown.name === filled.name) name.value = next.name;
  if (isOther || shown.prefix === filled.prefix) prefix.value = next.prefix;
  if (isOther || shown.subtitle === filled.subtitle) subtitle.value = next.subtitle;
  filled = next;
}, { immediate: true, flush: "sync" });

const { execute: save, loading: saving, error: saveError } = useApiCall(
  (id: string, changes: Parameters<typeof boardService.update>[1]) => boardService.update(id, changes),
);
const { execute: archive, loading: archiving } = useApiCall((id: string) => boardService.archive(id), { errorToast: true });
const { execute: remove, loading: deleting } = useApiCall(
  async (id: string) => {
    await boardService.remove(id);
    return true;
  },
  { errorToast: true },
);
const nameMatches = computed(() => !!board.value && typedName.value.trim() === board.value.name);

const nameError = computed(() => (!name.value.trim() ? "Enter a name." : (saveError.value?.fieldErrors.name?.[0] ?? null)));
const subtitleError = computed(() => saveError.value?.fieldErrors.subtitle?.[0] ?? null);
const prefixError = computed(() => {
  if (!isValidPrefix(prefix.value)) return "Use 2 to 6 letters, A to Z.";
  if (saveError.value && ["PREFIX_TAKEN", "PREFIX_LOCKED"].includes(saveError.value.code)) return saveError.value.message;
  return saveError.value?.fieldErrors.prefix?.[0] ?? null;
});

function onPrefixInput(value: string | number) {
  prefix.value = String(value).replace(/[^A-Za-z]/g, "").toUpperCase().slice(0, 6);
}

/**
 * Saves on blur or Enter, one request at a time. The fields stay editable while saving: an answer
 * only overwrites a field the user hasn't changed since the request went out, and a change made
 * meanwhile is saved right after. A new prefix moves the page to its new address.
 */
let saveAgain = false;
async function saveGeneral() {
  const b = board.value;
  if (!b || !name.value.trim() || !isValidPrefix(prefix.value)) return;
  if (saving.value) {
    saveAgain = true;
    return;
  }
  const sent = typed();
  const changes = {
    name: sent.name === b.name ? undefined : sent.name,
    prefix: sent.prefix === b.prefix ? undefined : sent.prefix,
    subtitle: sent.subtitle === (b.subtitle ?? "") ? undefined : sent.subtitle,
  };
  if (Object.values(changes).every((c) => c === undefined)) {
    saveError.value = null; // back to what is saved: an old "prefix taken" no longer applies
    return;
  }
  const updated = await save(b.id, changes);
  if (!updated) {
    saveAgain = false;
    return;
  }
  filled = sent; // what still says what was sent gets what was saved
  apply(updated);
  toast.success("Board saved");
  if (updated.prefix !== prefixParam.value) await router.replace(`/b/${updated.prefix}/settings`);
  if (saveAgain) {
    saveAgain = false;
    await saveGeneral();
  }
}

const workspace = useWorkspaceStore();

/** After stepping down or leaving: reload what this user may still do, or go home if the board is gone for them. */
async function onSelfChanged() {
  await workspace.loadBoards();
  if (workspace.boardByPrefix(prefixParam.value)) await load();
  else await router.push("/");
}

async function onDelete() {
  const b = board.value;
  // Enter in the name field submits too: one request at a time.
  if (!b || !nameMatches.value || deleting.value) return;
  if (!(await remove(b.id))) return;
  confirmDelete.value = false;
  workspace.removeBoard(b.id);
  toast.success(`${b.name} deleted`);
  await router.push("/boards/archived");
}

async function onArchive() {
  const b = board.value;
  confirmArchive.value = false;
  if (!b) return;
  const updated = await archive(b.id);
  if (!updated) return;
  apply(updated);
  toast.success(`${updated.name} archived`);
  await router.push(`/b/${updated.prefix}`);
}
</script>

<template>
  <div class="page-container">
    <LoadingState v-if="loading && !board" :rows="3" label="Loading board" />
    <EmptyState v-else-if="notFound" :icon="SearchX" title="Board not found" description="It doesn't exist, or you aren't a member of it." />
    <ErrorState v-else-if="error" :message="error.message" @retry="load" />

    <template v-else-if="board">
      <RouterLink
        :to="`/b/${board.prefix}`"
        class="-ml-2 flex h-8 w-fit items-center gap-1.5 rounded-lg px-2 text-sm text-muted-foreground transition-colors outline-none hover:bg-accent hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80"
      >
        <ArrowLeft class="size-4" /> Back to {{ board.name }}
      </RouterLink>

      <header class="mt-4 flex items-center gap-4">
        <BoardMark :prefix="board.prefix" class="size-12 rounded-xl text-sm sm:size-14 sm:text-base" />
        <div class="min-w-0">
          <p class="text-xs font-medium tracking-wide text-muted-foreground uppercase">Board settings</p>
          <h2 class="page-title truncate">{{ board.name }}</h2>
        </div>
      </header>

      <EmptyState
        v-if="!can('BoardManage') && !can('BoardManageMembers') && !can('BoardArchive')"
        class="mt-8"
        :icon="Lock"
        title="Read-only"
        :description="board.isArchived ? 'This board is archived.' : 'Only board admins can change this board.'"
      />

      <div class="@container mt-6 flex flex-col divide-y sm:mt-8">
        <SettingsSection
          v-if="can('BoardManage')"
          title="General"
          description="The board's name and subtitle, and the prefix every ticket key on it starts with."
          data-testid="board-general"
        >
          <div class="flex flex-col gap-5">
            <div class="flex flex-col gap-1.5">
              <Label for="board-name">Name</Label>
              <Input
                id="board-name"
                v-model="name"
                maxlength="100"
                class="sm:w-80"
                :aria-invalid="!!nameError"
                data-testid="board-name-input"
                @blur="saveGeneral"
                @keydown.enter.prevent="saveGeneral"
              />
              <p v-if="nameError" class="text-xs text-destructive">{{ nameError }}</p>
            </div>
            <div class="flex flex-col gap-1.5">
              <Label for="board-subtitle">Subtitle</Label>
              <Input
                id="board-subtitle"
                v-model="subtitle"
                :maxlength="MAX_SUBTITLE_LENGTH"
                class="max-w-xl"
                placeholder="What the board is for, or a link"
                :aria-invalid="!!subtitleError"
                aria-describedby="board-subtitle-hint"
                data-testid="board-subtitle-input"
                @blur="saveGeneral"
                @keydown.enter.prevent="saveGeneral"
              />
              <p v-if="subtitleError" class="text-xs text-destructive">{{ subtitleError }}</p>
              <p id="board-subtitle-hint" class="text-xs text-muted-foreground">Everyone sees it under the board's title. Addresses that start with https:// or www. become links.</p>
            </div>
            <div class="flex flex-col gap-1.5">
              <Label for="board-prefix">Prefix</Label>
              <div class="flex items-center gap-2">
                <Input
                  id="board-prefix"
                  :model-value="prefix"
                  maxlength="6"
                  class="w-32 font-mono tracking-wider uppercase"
                  :disabled="board.prefixLocked || !can('BoardChangePrefix')"
                  :aria-invalid="!!prefixError"
                  data-testid="board-prefix-input"
                  @update:model-value="onPrefixInput"
                  @blur="saveGeneral"
                  @keydown.enter.prevent="saveGeneral"
                />
                <Loader2 v-if="saving" class="size-4 animate-spin text-muted-foreground" />
              </div>
              <p v-if="prefixError" class="text-xs text-destructive" data-testid="board-prefix-error">{{ prefixError }}</p>
              <p v-else-if="board.prefixLocked" class="flex items-center gap-1 text-xs text-muted-foreground" data-testid="prefix-locked">
                <Lock class="size-3" /> Locked: tickets on this board already use {{ board.prefix }} in their keys.
              </p>
              <p v-else-if="!can('BoardChangePrefix')" class="text-xs text-muted-foreground" data-testid="prefix-admin-only">
                Only Workspace Admins can change the prefix.
              </p>
              <p v-else class="text-xs text-muted-foreground">Can change until the first ticket is created.</p>
            </div>
          </div>
        </SettingsSection>

        <BoardColumnsSection v-if="can('BoardManage')" :key="`columns-${board.id}`" :board="board" @changed="apply" />

        <BoardLabelsSection v-if="can('BoardManage')" :key="`labels-${board.id}`" :board-id="board.id" />

        <BoardFieldsSection v-if="can('BoardManage')" :key="`fields-${board.id}`" :board="board" @changed="apply" />

        <BoardTemplatesSection v-if="can('BoardManage')" :key="`templates-${board.id}`" :board-id="board.id" />

        <BoardAutoArchiveSection
          v-if="can('BoardManage') && !board.isArchived"
          :key="`auto-archive-${board.id}`"
          :board-id="board.id"
        />

        <BoardMembersSection
          v-if="can('BoardManageMembers')"
          :key="board.id"
          :board-id="board.id"
          :board-name="board.name"
          @self-changed="onSelfChanged"
        />

        <SettingsSection
          v-if="can('BoardManage')"
          title="Activity"
          description="Who did what on this board, and what was deleted."
          data-testid="board-activity"
        >
          <div class="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
            <p class="text-sm text-muted-foreground">
              Every change, newest first. Something deleted by mistake can be restored there for 30 days.
            </p>
            <Button variant="outline" class="shrink-0 self-start sm:self-auto" as-child data-testid="open-activity">
              <RouterLink :to="`/b/${board.prefix}/activity`">Open activity <ArrowRight class="size-4" /></RouterLink>
            </Button>
          </div>
        </SettingsSection>

        <SettingsSection
          v-if="can('BoardArchive') && !board.isArchived"
          title="Archive board"
          description="Hidden from the sidebar and read-only for everyone. You can restore it later."
          tone="danger"
          data-testid="board-archive"
        >
          <div class="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
            <p class="text-sm text-muted-foreground">
              Members can still open {{ board.name }}; nobody can change it until a Workspace Admin restores it.
            </p>
            <Button variant="outline" class="shrink-0 self-start sm:self-auto" :disabled="archiving" data-testid="archive-board" @click="confirmArchive = true">
              <Archive class="size-4" /> Archive
            </Button>
          </div>
        </SettingsSection>

        <SettingsSection
          v-if="can('BoardDelete')"
          title="Delete board"
          description="Removes the board for good. This can't be undone."
          tone="danger"
          data-testid="board-delete"
        >
          <div class="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
            <p class="text-sm text-muted-foreground">
              Everything on {{ board.name }} goes with it: tickets, comments, files, history, labels, recurring tickets and
              invites. The people stay.
            </p>
            <Button variant="destructive" class="shrink-0 self-start sm:self-auto" data-testid="delete-board" @click="confirmDelete = true">
              <Trash2 class="size-4" /> Delete
            </Button>
          </div>
        </SettingsSection>
      </div>
    </template>

    <!-- Not closable while it runs (Escape included): the result, or the error, shows in it. -->
    <AlertDialog :open="confirmDelete" @update:open="(open: boolean) => deleting || (confirmDelete = open)">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ board?.name }} for good?</AlertDialogTitle>
          <AlertDialogDescription>
            Its tickets, comments, files and history are removed and can't be brought back.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <form class="grid gap-2" @submit.prevent="onDelete">
          <Label for="delete-board-name" class="block leading-normal">Type <span class="font-semibold text-foreground">{{ board?.name }}</span> to confirm</Label>
          <Input id="delete-board-name" v-model="typedName" autocomplete="off" spellcheck="false" data-testid="delete-board-name" />
        </form>
        <AlertDialogFooter>
          <AlertDialogCancel :disabled="deleting">Cancel</AlertDialogCancel>
          <!-- A plain button, not AlertDialogAction: the dialog stays open while it runs and when it fails. -->
          <Button variant="destructive" :disabled="!nameMatches || deleting" data-testid="confirm-delete" @click="onDelete">
            <Loader2 v-if="deleting" class="size-4 animate-spin" /> Delete board
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>

    <AlertDialog v-model:open="confirmArchive">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Archive {{ board?.name }}?</AlertDialogTitle>
          <AlertDialogDescription>
            Nobody can change anything on it until a Workspace Admin restores it. Its members can still look at it.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="confirm-archive" @click="onArchive">Archive</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </div>
</template>
