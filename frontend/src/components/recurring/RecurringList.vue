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

async function load() {
  loading.value = true;
  error.value = null;
  try {
    tasks.value = await recurringService.list(props.boardId);
  } catch (err) {
    error.value = toApiError(err).message;
  } finally {
    loading.value = false;
  }
}
onMounted(load);
defineExpose({ load });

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
  <div class="flex flex-col gap-3" data-testid="recurring">
    <div class="flex items-center justify-between gap-2">
      <p class="text-sm text-muted-foreground">Tickets created for you on a schedule, at 06:00 on each date.</p>
      <Button v-if="canManage" size="sm" data-testid="recurring-new" @click="openNew"><Plus class="size-4" /> New recurring ticket</Button>
    </div>

    <LoadingState v-if="loading && !tasks.length" />
    <ErrorState v-else-if="error" :message="error" @retry="load" />
    <EmptyState
      v-else-if="empty"
      :icon="Repeat"
      title="No recurring tickets yet"
      :description="canManage ? 'Create one here, or use Repeat on a ticket.' : 'Board members can create them.'"
    />

    <ul v-else class="divide-y rounded-md border">
      <li
        v-for="task in tasks"
        :key="task.id"
        class="flex flex-col gap-2 px-3 py-2.5 sm:flex-row sm:items-center sm:gap-4"
        :class="task.isPaused || !task.nextRunDate ? 'text-muted-foreground' : ''"
        :data-testid="`recurring-row-${task.id}`"
      >
        <div class="min-w-0 flex-1">
          <div class="flex flex-wrap items-center gap-2">
            <span class="truncate font-medium" :class="task.isPaused || !task.nextRunDate ? '' : 'text-foreground'">{{ task.title }}</span>
            <Badge v-if="task.isPaused" variant="secondary">Paused</Badge>
            <Badge v-else-if="!task.nextRunDate" variant="outline">Ended</Badge>
            <LabelChips :labels="labelsOf(task)" />
          </div>
          <p class="text-sm text-muted-foreground">
            {{ describeRecurrence(task) }} · {{ columnName(task.columnId) }}
          </p>
        </div>
        <div class="flex items-center gap-3">
          <AssigneeAvatars :assignees="task.assignees.map((a) => ({ ...a, isDisabled: false }))" />
          <span class="w-36 text-sm whitespace-nowrap tabular-nums" data-testid="recurring-next">{{ nextText(task) }}</span>
          <div v-if="canManage" class="flex items-center">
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
          <AlertDialogDescription>No more tickets are created from it. Tickets it already created stay.</AlertDialogDescription>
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
