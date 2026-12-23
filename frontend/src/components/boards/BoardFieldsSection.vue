<script setup lang="ts">
import { computed, nextTick, ref, watch } from "vue";
import { VueDraggable } from "vue-draggable-plus";
import { ArrowDown, ArrowUp, GripVertical, RotateCcw } from "@lucide/vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
import { Button } from "@/components/ui/button";
import { Switch } from "@/components/ui/switch";
import { pointerDrag, useActiveDrag } from "@/composables/usePointerDrag";
import { useApiCall } from "@/composables/useApiCall";
import { TICKET_FIELDS } from "@/lib/ticketFields";
import { boardService, type Board, type BoardField } from "@/services/boards";

/** Board settings → Fields (#196): the order of the ticket's properties, and which ones show, for everyone on the board. */
const props = defineProps<{ board: Board }>();
const emit = defineEmits<{ changed: [board: Board] }>();

/** What is on screen: ahead of the server while a save runs. */
const fields = ref<BoardField[]>([]);
const saving = ref(false);
const dragging = ref(false);
useActiveDrag(dragging);
watch(() => props.board.fields, (saved) => {
  if (!saving.value) fields.value = [...saved];
}, { immediate: true });

const labelOf = (f: BoardField) => TICKET_FIELDS[f.key]?.label ?? f.key;
const isDefault = computed(() => {
  const order = Object.keys(TICKET_FIELDS);
  return fields.value.every((f, i) => !f.isHidden && f.key === order[i]);
});

const { execute: arrange } = useApiCall(boardService.arrangeFields, { errorToast: true });
/** What still has to go to the server: every field in order, or an empty list for the default. */
let next: BoardField[] | null = null;
/** One request at a time; a change made meanwhile goes after it. When one fails, what the server has comes back. */
async function save(list = fields.value) {
  next = list;
  if (saving.value) return;
  let saved = props.board.fields;
  // Dropped where it was.
  if (list.length && list.every((f, i) => f.key === saved[i]?.key && f.isHidden === saved[i]?.isHidden)) return;
  saving.value = true;
  const boardId = props.board.id;
  while (next) {
    const sending: BoardField[] = next;
    next = null;
    const updated = await arrange(boardId, sending);
    if (!updated) break;
    saved = updated.fields;
    emit("changed", updated);
  }
  next = null;
  saving.value = false;
  fields.value = [...saved];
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
  announced.value = `${labelOf(field)} moved to place ${index + by + 1} of ${list.length}`;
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
  const order = Object.keys(TICKET_FIELDS);
  fields.value = [...fields.value]
    .sort((a, b) => order.indexOf(a.key) - order.indexOf(b.key))
    .map((f) => ({ ...f, isHidden: false }));
  void save([]); // no layout of its own any more: a property added in a later version gets its usual place
}
</script>

<template>
  <SettingsSection
    title="Fields"
    description="The properties at the top of every ticket on this board. Put them in the order you want and switch off what you don't use. Hiding one keeps its values."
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
            <component :is="TICKET_FIELDS[field.key]?.icon" class="size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
            <span class="truncate font-medium">{{ labelOf(field) }}</span>
            <span v-if="field.isHidden" class="text-xs">Hidden</span>
          </span>
          <div class="flex items-center">
            <Button
              variant="ghost"
              size="icon"
              class="size-8"
              data-move
              :disabled="index === 0"
              :aria-label="`Move ${labelOf(field)} up`"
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
              :aria-label="`Move ${labelOf(field)} down`"
              data-testid="field-down"
              @click="move(index, 1)"
            >
              <ArrowDown class="size-4" />
            </Button>
          </div>
          <Switch
            :model-value="!field.isHidden"
            :aria-label="`Show ${labelOf(field)}`"
            data-testid="field-show"
            @update:model-value="(on: boolean) => show(field, on)"
          />
        </li>
      </VueDraggable>
    </div>
    <div class="flex flex-wrap items-center justify-between gap-2 border-t bg-muted/40 px-4 py-3 sm:px-5">
      <p class="text-xs text-muted-foreground">Title, status and description always show.</p>
      <Button variant="ghost" size="sm" class="-mr-2 text-muted-foreground" :disabled="isDefault" data-testid="fields-reset" @click="reset">
        <RotateCcw class="size-4" /> Reset
      </Button>
    </div>
    <p class="sr-only" role="status">{{ announced }}</p>
  </SettingsSection>
</template>
