<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import { ArrowDown, ArrowUp, Lock, Plus, Trash2 } from "@lucide/vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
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
import { useAppToast } from "@/composables/useAppToast";
import { useColumnActions } from "@/composables/useColumnActions";
import { COLUMN_CATEGORY_LABELS, COLUMN_MAX_NAME, type Board, type Column, type ColumnCategory } from "@/services/boards";

const props = defineProps<{ board: Board }>();
const emit = defineEmits<{ changed: [board: Board] }>();

const toast = useAppToast();
const MAX_NAME = COLUMN_MAX_NAME;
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

const actions = useColumnActions(() => props.board, (board) => emit("changed", board));
const pending = actions.pending;

const nameError = (id: string) => (drafts[id]?.trim() ? null : "Enter a name.");

async function rename(column: Column) {
  const sent = drafts[column.id]?.trim() ?? "";
  if (!sent) {
    drafts[column.id] = column.name; // a column always has a name: put the saved one back
    return;
  }
  if (sent === column.name) return;
  const board = await actions.rename(column, sent);
  const saved = board?.columns.find((c) => c.id === column.id);
  // Keep whatever was typed while the request was on its way.
  if (saved && drafts[column.id]?.trim() === sent) drafts[column.id] = saved.name;
  if (saved) toast.success(`Column renamed to ${sent}`); // it saves on blur: say that it did (#90)
}

async function recategorise(column: Column, value: unknown) {
  const category = value as ColumnCategory;
  if (category === column.category) return;
  const board = await actions.recategorise(column, category);
  if (board) toast.success(`${column.name} is now ${COLUMN_CATEGORY_LABELS[category as keyof typeof COLUMN_CATEGORY_LABELS]}`);
}

function move(columnId: string, direction: -1 | 1) {
  void actions.moveBy(columnId, direction);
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
  const board = await actions.remove(column.id);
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
  const board = await actions.add(name, newCategory.value);
  if (board) {
    newName.value = "";
    newTouched.value = false;
  }
}
</script>

<template>
  <SettingsSection
    title="Columns"
    description="The category decides what a column means: tickets entering a Done column count as completed. The Backlog column always comes first and is shown as the Backlog tab."
    flush
    data-testid="board-columns-settings"
  >
    <ul class="flex flex-col divide-y">
      <li v-if="backlog" class="flex items-center gap-3 px-4 py-3 sm:px-5" data-testid="column-row-backlog">
        <StatusGlyph category="Backlog" class="size-4" />
        <Input
          v-model="drafts[backlog.id]"
          :maxlength="MAX_NAME"
          class="h-8 flex-1"
          aria-label="Backlog column name"
          data-testid="column-name"
          @blur="rename(backlog)"
          @keydown.enter.prevent="rename(backlog)"
        />
        <span
          class="inline-flex h-8 w-36 shrink-0 items-center gap-1.5 rounded-lg bg-muted px-3 text-sm text-muted-foreground"
        ><Lock class="size-3.5" /> Backlog</span>
        <span class="hidden lg:block lg:w-24" aria-hidden="true" />
      </li>
      <li
        v-for="(column, index) in columns"
        :key="column.id"
        class="flex flex-wrap items-center gap-x-3 gap-y-2 px-4 py-3 sm:flex-nowrap sm:px-5"
        :data-testid="`column-row-${column.name}`"
      >
        <StatusGlyph :category="column.category" class="size-4" />
        <div class="flex min-w-0 flex-1 basis-40 flex-col gap-1">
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
          <SelectTrigger size="sm" class="ml-7 w-36 sm:ml-0" :aria-label="`Category of ${column.name}`" data-testid="column-category">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem v-for="[value, label] in categories" :key="value" :value="value">
              <StatusGlyph :category="value" />{{ label }}
            </SelectItem>
          </SelectContent>
        </Select>
        <div class="ml-auto flex items-center lg:w-24 lg:justify-end">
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

    <form
      class="flex flex-wrap items-start gap-x-3 gap-y-2 border-t bg-muted/40 px-4 py-3.5 sm:flex-nowrap sm:px-5"
      novalidate
      data-testid="add-column-form"
      @submit.prevent="add"
    >
      <Plus class="mt-2 size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
      <div class="flex min-w-0 flex-1 basis-40 flex-col gap-1">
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
        <SelectTrigger size="sm" class="ml-7 w-36 sm:ml-0" aria-label="New column category" data-testid="new-column-category">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          <SelectItem v-for="[value, label] in categories" :key="value" :value="value">
            <StatusGlyph :category="value" />{{ label }}
          </SelectItem>
        </SelectContent>
      </Select>
      <Button type="submit" size="sm" variant="outline" class="lg:w-24" :disabled="pending > 0" data-testid="add-column">
        Add column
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
  </SettingsSection>
</template>
