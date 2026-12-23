<script setup lang="ts">
import { computed, nextTick, ref, watch } from "vue";
import { VueDraggable } from "vue-draggable-plus";
import { ArrowDown, ArrowUp, GripVertical, Pencil, Plus, RotateCcw } from "@lucide/vue";
import FieldDialog from "@/components/boards/FieldDialog.vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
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
import { Switch } from "@/components/ui/switch";
import { pointerDrag, useActiveDrag } from "@/composables/usePointerDrag";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { CUSTOM_FIELD_TYPES, fieldIcon, fieldLabel, TICKET_FIELDS } from "@/lib/ticketFields";
import { boardService, CUSTOM_FIELD_MAX_PER_BOARD, customFieldService, type Board, type BoardField } from "@/services/boards";

/**
 * Board settings → Fields: the order of the ticket's properties and which ones show, for everyone on the board (#196), and
 * the board's own fields (#197).
 */
const props = defineProps<{ board: Board }>();
const emit = defineEmits<{ changed: [board: Board] }>();

const toast = useAppToast();
/** What is on screen: ahead of the server while a save runs. */
const fields = ref<BoardField[]>([]);
const saving = ref(false);
const dragging = ref(false);
useActiveDrag(dragging);
let saveAgain = false;
watch(() => props.board.fields, (saved) => {
  if (!saving.value) fields.value = [...saved];
}, { immediate: true });

/** The built-in ones first, in their usual order; the board's own keep theirs. */
const defaults = computed(() => {
  const order = Object.keys(TICKET_FIELDS);
  const place = (f: BoardField) => (f.type ? order.length : order.indexOf(f.key));
  return [...fields.value].sort((a, b) => place(a) - place(b));
});
const isDefault = computed(() => fields.value.every((f, i) => !f.isHidden && f.key === defaults.value[i]!.key));

/** The whole list, one request at a time; a change made meanwhile goes after it. When it fails the saved list comes back. */
async function save(list = fields.value) {
  if (saving.value) {
    saveAgain = true;
    return;
  }
  // Dropped where it was.
  if (list.every((f, i) => f.key === props.board.fields[i]?.key && f.isHidden === props.board.fields[i]?.isHidden)) return;
  saving.value = true;
  const boardId = props.board.id;
  try {
    let updated: Board;
    do {
      saveAgain = false;
      updated = await boardService.arrangeFields(boardId, list);
      list = fields.value;
    } while (saveAgain);
    saving.value = false;
    fields.value = [...updated.fields];
    emit("changed", updated);
  } catch (err) {
    saving.value = false;
    saveAgain = false;
    fields.value = [...props.board.fields];
    toast.error(toApiError(err).message);
  }
}

function onDragEnd() {
  dragging.value = false;
  void save();
}

/** Read out: a moved row says nothing by itself. */
const announced = ref("");
const rows = ref<HTMLElement | null>(null);
async function move(index: number, by: -1 | 1) {
  const list = [...fields.value];
  const [field] = list.splice(index, 1);
  if (!field) return;
  list.splice(index + by, 0, field);
  fields.value = list;
  announced.value = `${fieldLabel(field)} moved to place ${index + by + 1} of ${list.length}`;
  void save();
  // The row moved in the page, which drops the focus; at the end of the list its button is disabled.
  await nextTick();
  const buttons = rows.value?.querySelectorAll<HTMLButtonElement>(`[data-field="${field.key}"] [data-move]`);
  const wanted = by < 0 ? buttons?.[0] : buttons?.[1];
  (wanted?.disabled ? (by < 0 ? buttons?.[1] : buttons?.[0]) : wanted)?.focus();
}
function show(field: BoardField, on: boolean) {
  fields.value = fields.value.map((f) => (f.key === field.key ? { ...f, isHidden: !on } : f));
  void save();
}
function reset() {
  fields.value = defaults.value.map((f) => ({ ...f, isHidden: false }));
  void save();
}

const custom = computed(() => fields.value.filter((f) => f.type));
const full = computed(() => custom.value.length >= CUSTOM_FIELD_MAX_PER_BOARD);
const dialogOpen = ref(false);
const editing = ref<BoardField | null>(null);
function openDialog(field: BoardField | null) {
  editing.value = field;
  dialogOpen.value = true;
}

/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const deleteTarget = ref<BoardField | null>(null);
const confirmOpen = ref(false);
/** How many tickets lose something: undefined while it is read, null when that failed. */
const inUse = ref<number | null>();
async function askDelete(field: BoardField) {
  dialogOpen.value = false;
  deleteTarget.value = field;
  inUse.value = undefined;
  confirmOpen.value = true;
  try {
    const { tickets } = await customFieldService.usage(props.board.id, field.key);
    if (deleteTarget.value === field) inUse.value = tickets;
  } catch {
    if (deleteTarget.value === field) inUse.value = null;
  }
}
const deleteText = computed(() => {
  if (inUse.value === undefined) return "Checking which tickets use it…";
  if (inUse.value === null) return "What tickets have in it is deleted too. This can't be undone.";
  if (inUse.value === 0) return "No ticket has anything in it.";
  return `${inUse.value} ${inUse.value === 1 ? "ticket has" : "tickets have"} something in it. That is deleted too, and can't be undone.`;
});
async function remove() {
  const target = deleteTarget.value;
  if (!target) return;
  try {
    emit("changed", await customFieldService.remove(props.board.id, target.key));
    toast.success(`Field ${fieldLabel(target)} deleted`);
  } catch (err) {
    toast.error(toApiError(err).message);
  }
}
</script>

<template>
  <SettingsSection
    title="Fields"
    description="The properties at the top of every ticket on this board. Put them in the order you want, switch off what you don't use, and add your own. Hiding one keeps its values."
    flush
    data-testid="board-fields"
  >
    <div ref="rows">
      <VueDraggable
        v-model="fields"
        v-bind="pointerDrag"
        tag="ul"
        handle=".field-handle"
        class="flex flex-col divide-y select-none"
        :animation="150"
        @start="dragging = true"
        @end="onDragEnd"
      >
        <li
          v-for="(field, index) in fields"
          :key="field.key"
          class="flex items-center gap-3 py-2.5 pr-4 pl-2 sm:pr-5 sm:pl-3"
          :data-field="field.key"
          :data-testid="`field-row-${field.key}`"
        >
          <span class="field-handle -my-2.5 flex cursor-grab items-center self-stretch px-1 text-muted-foreground/60 max-sm:hidden" aria-hidden="true">
            <GripVertical class="size-4" />
          </span>
          <span class="flex min-w-0 flex-1 items-center gap-2.5 text-sm max-sm:pl-2" :class="field.isHidden && 'text-muted-foreground'">
            <component :is="fieldIcon(field)" class="size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
            <span class="flex min-w-0 flex-wrap items-baseline gap-x-2.5">
              <span class="font-medium wrap-anywhere">{{ fieldLabel(field) }}</span>
              <span v-if="field.type || field.isHidden" class="text-xs text-muted-foreground">
                {{ [field.type && CUSTOM_FIELD_TYPES[field.type].label, field.isHidden && "Hidden"].filter(Boolean).join(" · ") }}
              </span>
            </span>
          </span>
          <div class="flex shrink-0 items-center">
            <Button
              v-if="field.type"
              variant="ghost"
              size="icon"
              class="size-8"
              :aria-label="`Edit ${fieldLabel(field)}`"
              data-testid="field-edit"
              @click="openDialog(field)"
            >
              <Pencil class="size-4" />
            </Button>
            <Button
              variant="ghost"
              size="icon"
              class="size-8"
              data-move
              :disabled="index === 0"
              :aria-label="`Move ${fieldLabel(field)} up`"
              data-testid="field-up"
              @click="move(index, -1)"
            >
              <ArrowUp class="size-4" />
            </Button>
            <Button
              variant="ghost"
              size="icon"
              class="size-8"
              data-move
              :disabled="index === fields.length - 1"
              :aria-label="`Move ${fieldLabel(field)} down`"
              data-testid="field-down"
              @click="move(index, 1)"
            >
              <ArrowDown class="size-4" />
            </Button>
          </div>
          <Switch
            :model-value="!field.isHidden"
            :aria-label="`Show ${fieldLabel(field)}`"
            data-testid="field-show"
            @update:model-value="(on: boolean) => show(field, on)"
          />
        </li>
      </VueDraggable>
    </div>
    <div class="flex flex-wrap items-center justify-between gap-2 border-t bg-muted/40 px-4 py-3 sm:px-5">
      <div class="flex flex-wrap items-center gap-x-3 gap-y-1">
        <Button variant="outline" size="sm" :disabled="full" data-testid="field-add" @click="openDialog(null)">
          <Plus class="size-4" /> Add field
        </Button>
        <p v-if="full" class="text-xs text-muted-foreground">A board can have {{ CUSTOM_FIELD_MAX_PER_BOARD }} fields of its own.</p>
      </div>
      <Button variant="ghost" size="sm" class="-mr-2 text-muted-foreground" :disabled="isDefault" data-testid="fields-reset" @click="reset">
        <RotateCcw class="size-4" /> Reset
      </Button>
    </div>
    <p class="sr-only" role="status">{{ announced }}</p>

    <FieldDialog v-model:open="dialogOpen" :board-id="board.id" :field="editing" @saved="(b) => emit('changed', b)" @remove="askDelete" />
    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete the field {{ deleteTarget && fieldLabel(deleteTarget) }}?</AlertDialogTitle>
          <AlertDialogDescription aria-live="polite" data-testid="field-delete-text">
            {{ deleteText }}<template v-if="inUse"> To keep it, hide the field instead.</template>
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction class="bg-destructive text-white hover:bg-destructive/90" :disabled="inUse === undefined" data-testid="field-delete-confirm" @click="remove">Delete field</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </SettingsSection>
</template>
