<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { Loader2, Pause, Pencil, Play, Plus, Repeat, Trash2 } from "@lucide/vue";
import RecurringDialog from "@/components/recurring/RecurringDialog.vue";
import AssigneeAvatars from "@/components/tickets/AssigneeAvatars.vue";
import LabelChips from "@/components/tickets/LabelChips.vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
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
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { useAppToast } from "@/composables/useAppToast";
import { RESTORABLE } from "@/lib/deletions";
import { formatDay } from "@/lib/activity";
import { describeRecurrence } from "@/lib/recurrence";
import { toApiError } from "@/lib/apiError";
import { recurringService, type RecurringTask } from "@/services/recurring";
import type { UserRef } from "@/services/tickets";
import type { Column } from "@/services/boards";
import type { Label } from "@/services/labels";

const props = defineProps<{
  boardId: string;
  columns: Column[];
  labels: Label[];
  people: UserRef[];
  today: string;
  canManage: boolean;
}>();
const toast = useAppToast();

const tasks = ref<RecurringTask[]>([]);
const loading = ref(true);
const error = ref<string | null>(null);
/** Ids with a pause, resume or delete running. */
const busy = ref(new Set<string>());

let asked = 0;
let shown = 0;
/** An answer older than the one on screen is dropped: it can still have what was deleted since. */
async function read() {
  const request = ++asked;
  const list = await recurringService.list(props.boardId);
  if (request < shown) return;
  shown = request;
  tasks.value = list;
  error.value = null;
}
async function load() {
  const before = shown;
  loading.value = true;
  error.value = null;
  try {
    await read();
  } catch (err) {
    if (shown === before) error.value = toApiError(err).message;
  } finally {
    loading.value = false;
  }
}
/** The board changed elsewhere: read it again in the background. When that fails, the list stays as it is. */
const refresh = () => read().catch(() => {});
onMounted(load);
defineExpose({ load, refresh });

const dialogOpen = ref(false);
const editing = ref<RecurringTask | null>(null);
function openNew() {
  editing.value = null;
  dialogOpen.value = true;
}
function openEdit(task: RecurringTask) {
  editing.value = task;
  dialogOpen.value = true;
}
/** The server orders the list (next run first, paused last); a save re-reads it. */
const onSaved = () => void load();

async function run(task: RecurringTask, action: () => Promise<void>) {
  if (busy.value.has(task.id)) return;
  busy.value.add(task.id);
  try {
    await action();
  } catch (err) {
    toast.error(toApiError(err).message);
  } finally {
    busy.value.delete(task.id);
  }
}

const togglePaused = (task: RecurringTask) =>
  run(task, async () => {
    await recurringService.setPaused(props.boardId, task.id, !task.isPaused);
    toast.success(task.isPaused ? `${task.title} resumed` : `${task.title} paused`);
    await load();
  });

/** Kept after the dialog closes: its Delete button closes it before its click runs. */
const confirming = ref<RecurringTask | null>(null);
const confirmOpen = ref(false);
function askDelete(task: RecurringTask) {
  confirming.value = task;
  confirmOpen.value = true;
}
const remove = (task: RecurringTask) =>
  run(task, async () => {
    await recurringService.remove(props.boardId, task.id);
    tasks.value = tasks.value.filter((t) => t.id !== task.id);
    toast.success(`${task.title} deleted`);
  });

const columnName = (id: string) => props.columns.find((c) => c.id === id)?.name ?? "";
const labelsOf = (task: RecurringTask) => props.labels.filter((l) => task.labelIds.includes(l.id));
const nextText = (task: RecurringTask) =>
  task.isPaused ? "Paused" : task.nextRunDate ? `Next: ${task.nextRunDate === props.today ? "today" : formatDay(task.nextRunDate)}` : "Ended";
const empty = computed(() => !loading.value && !error.value && tasks.value.length === 0);
</script>

<template>
  <!-- The list keeps to the page width; an empty state is centred in the whole tab (#180). -->
  <div class="flex min-h-full flex-col gap-3" data-testid="recurring">
    <div class="flex w-full max-w-5xl items-center justify-between gap-x-4 gap-y-3 max-sm:flex-col max-sm:items-start">
      <p class="text-sm text-muted-foreground">Tickets created for you on a schedule, at 06:00 on each date.</p>
      <Button v-if="canManage" size="sm" class="shrink-0" data-testid="recurring-new" @click="openNew"><Plus class="size-4" /> New recurring ticket</Button>
    </div>

    <LoadingState v-if="loading && !tasks.length" class="max-w-5xl" />
    <ErrorState v-else-if="error" :message="error" @retry="load" />
    <EmptyState
      v-else-if="empty"
      :icon="Repeat"
      title="No recurring tickets yet"
      :description="canManage ? 'Create one here, or use Repeat on a ticket.' : 'Board members can create them.'"
    />

    <!-- One card, rows divided by rules: a repeat icon (dimmed when it won't run), the title and its rhythm,
         then who gets it and when it runs next. -->
    <ul v-else class="list-card w-full max-w-5xl">
      <li
        v-for="task in tasks"
        :key="task.id"
        class="flex flex-col gap-2 px-4 py-3 sm:flex-row sm:items-center sm:gap-4"
        :class="task.isPaused || !task.nextRunDate ? 'text-muted-foreground' : ''"
        :data-testid="`recurring-row-${task.id}`"
      >
        <div class="flex min-w-0 flex-1 items-start gap-3">
          <span
            :class="[
              'mt-0.5 flex size-8 shrink-0 items-center justify-center rounded-lg',
              task.isPaused || !task.nextRunDate ? 'bg-muted text-muted-foreground' : 'bg-highlight/60 text-highlight-foreground dark:bg-highlight/15 dark:text-highlight',
            ]"
            aria-hidden="true"
          >
            <Repeat class="size-4" />
          </span>
          <div class="min-w-0 flex-1">
            <div class="flex flex-wrap items-center gap-2">
              <span class="truncate font-medium" :class="task.isPaused || !task.nextRunDate ? '' : 'text-foreground'">{{ task.title }}</span>
              <Badge v-if="task.isPaused" variant="secondary">Paused</Badge>
              <Badge v-else-if="!task.nextRunDate" variant="outline">Ended</Badge>
              <LabelChips :labels="labelsOf(task)" />
            </div>
            <p class="mt-0.5 text-[13px] text-muted-foreground">
              {{ describeRecurrence(task) }} · {{ columnName(task.columnId) }}
            </p>
          </div>
        </div>
        <div class="flex items-center gap-3 max-sm:pl-11">
          <AssigneeAvatars :assignees="task.assignees.map((a) => ({ ...a, isDisabled: false }))" />
          <span
            class="w-28 text-[13px] font-medium whitespace-nowrap tabular-nums"
            :class="task.isPaused || !task.nextRunDate ? 'text-muted-foreground' : 'text-foreground'"
            data-testid="recurring-next"
          >{{ nextText(task) }}</span>
          <div v-if="canManage" class="ml-auto flex items-center text-muted-foreground">
            <Button size="icon-sm" variant="ghost" :aria-label="`Edit ${task.title}`" data-testid="recurring-edit" @click="openEdit(task)">
              <Pencil class="size-4" />
            </Button>
            <Button
              size="icon-sm"
              variant="ghost"
              :aria-label="task.isPaused ? `Resume ${task.title}` : `Pause ${task.title}`"
              :disabled="busy.has(task.id)"
              data-testid="recurring-pause"
              @click="togglePaused(task)"
            >
              <Loader2 v-if="busy.has(task.id)" class="size-4 animate-spin" />
              <Play v-else-if="task.isPaused" class="size-4" />
              <Pause v-else class="size-4" />
            </Button>
            <Button
              size="icon-sm"
              variant="ghost"
              :aria-label="`Delete ${task.title}`"
              :disabled="busy.has(task.id)"
              data-testid="recurring-delete"
              @click="askDelete(task)"
            >
              <Trash2 class="size-4" />
            </Button>
          </div>
        </div>
      </li>
    </ul>

    <RecurringDialog
      v-model:open="dialogOpen"
      :board-id="boardId"
      :columns="columns"
      :labels="labels"
      :people="people"
      :today="today"
      :task="editing"
      @saved="onSaved"
    />

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ confirming?.title }}?</AlertDialogTitle>
          <AlertDialogDescription>No more tickets are created from it. Tickets it already created stay. {{ RESTORABLE }}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction
            class="bg-destructive text-white hover:bg-destructive/90"
            data-testid="confirm-delete-recurring"
            @click="confirming && remove(confirming)"
          >
            Delete
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </div>
</template>
