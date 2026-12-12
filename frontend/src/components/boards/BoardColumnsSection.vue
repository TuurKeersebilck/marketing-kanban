<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import { ArrowDown, ArrowUp, Lock, Plus, Trash2 } from "@lucide/vue";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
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
import { toApiError } from "@/lib/apiError";
import { useAppToast } from "@/composables/useAppToast";
import { COLUMN_CATEGORY_LABELS, columnService, type Board, type Column, type ColumnCategory } from "@/services/boards";

const props = defineProps<{ board: Board }>();
const emit = defineEmits<{ changed: [board: Board] }>();

const toast = useAppToast();
const MAX_NAME = 50;
const categories = Object.entries(COLUMN_CATEGORY_LABELS) as [Exclude<ColumnCategory, "Backlog">, string][];

const backlog = computed(() => props.board.columns.find((c) => c.category === "Backlog"));
const columns = computed(() => props.board.columns.filter((c) => c.category !== "Backlog"));

/** What is typed in each name field. Filled when a column first shows up; after that only a save overwrites it. */
const drafts = reactive<Record<string, string>>({});
watch(
  () => props.board.columns,
  (cols) => {
    for (const c of cols) if (drafts[c.id] === undefined) drafts[c.id] = c.name;
  },
  { immediate: true },
);

/**
 * One column request at a time, in order: each answer is the whole board, so an older answer
 * arriving last would undo a newer one. Errors (LAST_DONE_COLUMN, ...) become a toast.
 */
const pending = ref(0);
let queue: Promise<unknown> = Promise.resolve();
function run(action: () => Promise<Board>): Promise<Board | undefined> {
  pending.value++;
  const result = queue.then(async () => {
    try {
      const board = await action();
      emit("changed", board);
      return board;
    } catch (err) {
      toast.error(toApiError(err).message);
      return undefined;
    } finally {
      pending.value--;
    }
  });
  queue = result;
  return result;
}

const nameError = (id: string) => (drafts[id]?.trim() ? null : "Enter a name.");

/** The column as the latest answer has it: queued actions run later than the click that made them. */
const current = (id: string) => props.board.columns.find((c) => c.id === id);

async function rename(column: Column) {
  const sent = drafts[column.id]?.trim() ?? "";
  if (!sent) {
    drafts[column.id] = column.name; // a column always has a name: put the saved one back
    return;
  }
  if (sent === column.name) return;
  const board = await run(async () => {
    const latest = current(column.id) ?? column;
    return columnService.update(props.board.id, column.id, sent, latest.category);
  });
  const saved = board?.columns.find((c) => c.id === column.id);
  // Keep whatever was typed while the request was on its way.
  if (saved && drafts[column.id]?.trim() === sent) drafts[column.id] = saved.name;
  if (saved) toast.success(`Column renamed to ${saved.name}`); // it saves on blur: say that it did (#90)
}

async function recategorise(column: Column, value: unknown) {
  const category = value as ColumnCategory;
  if (category === column.category) return;
  const board = await run(async () => {
    const latest = current(column.id) ?? column;
    return columnService.update(props.board.id, column.id, latest.name, category);
  });
  if (board) toast.success(`${column.name} is now ${COLUMN_CATEGORY_LABELS[category as keyof typeof COLUMN_CATEGORY_LABELS]}`);
}

function move(columnId: string, direction: -1 | 1) {
  void run(async () => {
    // Worked out when the request goes, from the latest order: earlier clicks may have moved things.
    const list = columns.value;
    const index = list.findIndex((c) => c.id === columnId);
    if (index < 0 || (direction === -1 && index === 0) || (direction === 1 && index === list.length - 1)) return props.board;
    const afterId = direction === -1 ? (list[index - 2]?.id ?? null) : list[index + 1]!.id;
    return columnService.move(props.board.id, columnId, afterId);
  });
}

/** Kept apart from the open flag: AlertDialogAction closes the dialog before its click handler runs. */
const deleteTarget = ref<Column | null>(null);
const confirmDeleteOpen = ref(false);
function askDelete(column: Column) {
  deleteTarget.value = column;
  confirmDeleteOpen.value = true;
}
async function remove() {
  const column = deleteTarget.value;
  confirmDeleteOpen.value = false;
  if (!column) return;
  const board = await run(() => columnService.remove(props.board.id, column.id));
  if (board) {
    delete drafts[column.id];
    toast.success(`${column.name} deleted`);
  }
}

const newName = ref("");
const newCategory = ref<ColumnCategory>("Started");
const newTouched = ref(false);
const newError = computed(() => (newTouched.value && !newName.value.trim() ? "Enter a name." : null));
async function add() {
  newTouched.value = true;
  const name = newName.value.trim();
  if (!name) return;
  const board = await run(() => columnService.add(props.board.id, name, newCategory.value));
  if (board) {
    newName.value = "";
    newTouched.value = false;
  }
}
</script>

<template>
  <section class="rounded-xl border bg-card p-5" data-testid="board-columns-settings">
    <div class="mb-4">
      <h2 class="font-medium">Columns</h2>
      <p class="text-sm text-muted-foreground">
        The category decides what a column means: tickets entering a Done column count as completed.
      </p>
    </div>

    <ul class="flex flex-col divide-y rounded-lg border">
      <li v-if="backlog" class="flex items-center gap-3 px-3 py-2.5" data-testid="column-row-backlog">
        <Input
          v-model="drafts[backlog.id]"
          :maxlength="MAX_NAME"
          class="h-8 flex-1"
          aria-label="Backlog column name"
          data-testid="column-name"
          @blur="rename(backlog)"
          @keydown.enter.prevent="rename(backlog)"
        />
        <Badge variant="secondary" class="gap-1"><Lock class="size-3" /> Backlog</Badge>
        <span class="hidden text-xs text-muted-foreground sm:inline">Always first, shown as the Backlog tab</span>
      </li>
      <li
        v-for="(column, index) in columns"
        :key="column.id"
        class="flex flex-wrap items-center gap-2 px-3 py-2.5 sm:flex-nowrap sm:gap-3"
        :data-testid="`column-row-${column.name}`"
      >
        <div class="flex min-w-40 flex-1 flex-col gap-1">
          <Input
            v-model="drafts[column.id]"
            :maxlength="MAX_NAME"
            class="h-8"
            :aria-label="`Name of ${column.name}`"
            :aria-invalid="!!nameError(column.id)"
            data-testid="column-name"
            @blur="rename(column)"
            @keydown.enter.prevent="rename(column)"
          />
          <p v-if="nameError(column.id)" class="text-xs text-destructive">{{ nameError(column.id) }}</p>
        </div>
        <Select :model-value="column.category" @update:model-value="(v) => recategorise(column, v)">
          <SelectTrigger size="sm" class="w-36" :aria-label="`Category of ${column.name}`" data-testid="column-category">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem v-for="[value, label] in categories" :key="value" :value="value">{{ label }}</SelectItem>
          </SelectContent>
        </Select>
        <div class="flex items-center">
          <Button
            variant="ghost"
            size="icon"
            class="size-8"
            :disabled="index === 0"
            :aria-label="`Move ${column.name} up`"
            data-testid="column-up"
            @click="move(column.id, -1)"
          >
            <ArrowUp class="size-4" />
          </Button>
          <Button
            variant="ghost"
            size="icon"
            class="size-8"
            :disabled="index === columns.length - 1"
            :aria-label="`Move ${column.name} down`"
            data-testid="column-down"
            @click="move(column.id, 1)"
          >
            <ArrowDown class="size-4" />
          </Button>
          <Button
            variant="ghost"
            size="icon"
            class="size-8"
            :aria-label="`Delete ${column.name}`"
            data-testid="column-delete"
            @click="askDelete(column)"
          >
            <Trash2 class="size-4" />
          </Button>
        </div>
      </li>
    </ul>

    <form class="mt-4 flex flex-wrap items-start gap-2 sm:flex-nowrap" novalidate data-testid="add-column-form" @submit.prevent="add">
      <div class="flex min-w-40 flex-1 flex-col gap-1">
        <Input
          v-model="newName"
          :maxlength="MAX_NAME"
          placeholder="New column name"
          class="h-8"
          aria-label="New column name"
          :aria-invalid="!!newError"
          data-testid="new-column-name"
        />
        <p v-if="newError" class="text-xs text-destructive">{{ newError }}</p>
      </div>
      <Select v-model="newCategory">
        <SelectTrigger size="sm" class="w-36" aria-label="New column category" data-testid="new-column-category">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          <SelectItem v-for="[value, label] in categories" :key="value" :value="value">{{ label }}</SelectItem>
        </SelectContent>
      </Select>
      <Button type="submit" size="sm" variant="outline" :disabled="pending > 0" data-testid="add-column">
        <Plus class="size-4" /> Add column
      </Button>
    </form>

    <AlertDialog v-model:open="confirmDeleteOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ deleteTarget?.name }}?</AlertDialogTitle>
          <AlertDialogDescription>
            Only empty columns can be deleted, archived tickets included. A board always keeps its Backlog column and at least one Done column.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="confirm-delete-column" @click="remove">Delete</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </section>
</template>
