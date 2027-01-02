<script setup lang="ts">
import { computed, ref } from "vue";
import { Plus } from "@lucide/vue";
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { LABEL_MAX_NAME, LABEL_SWATCH_CLASSES, sameLabelName, type Label } from "@/services/labels";

const props = defineProps<{
  /** On the ticket. */
  selected: Label[];
  /** The board's labels. */
  options: Label[];
  disabled?: boolean;
  /** May create a label by typing its name (#92: LabelCreate, everyone on the board). */
  canCreate?: boolean;
  /** For several tickets (#257): on some of them (`selected`: on all of them). Each choice closes the menu. */
  partly?: Label[];
}>();
const emit = defineEmits<{ toggle: [labelId: string, add: boolean]; create: [name: string] }>();

const has = (id: string) => props.selected.some((l) => l.id === id);
const state = (id: string) => has(id) || (props.partly?.some((l) => l.id === id) ? "indeterminate" : false);

/** Typed in the field at the top: narrows the list and, with nothing of that name, offers to create it. */
const query = ref("");
const typed = computed(() => query.value.trim());
const shown = computed(() => {
  const q = typed.value.toUpperCase();
  return q ? props.options.filter((l) => l.name.toUpperCase().includes(q)) : props.options;
});
const exact = computed(() => props.options.find((l) => sameLabelName(l.name, typed.value)) ?? null);
const offerCreate = computed(() => !!props.canCreate && !!typed.value && !exact.value);

const open = ref(false);
const field = ref<HTMLInputElement | null>(null);
function onOpen(value: boolean) {
  open.value = value;
  if (!value) query.value = "";
}
/** Typing goes straight into the field: the menu would otherwise focus itself. */
function focusField(event: Event) {
  if (!field.value) return;
  event.preventDefault();
  field.value.focus();
}

function create() {
  if (!offerCreate.value) return;
  emit("create", typed.value);
  open.value = false;
  query.value = "";
}

/** Enter: put on the label of exactly that name (already on: nothing to do, the field clears), or create it. */
function onEnter(event: KeyboardEvent) {
  if (event.isComposing) return;
  if (exact.value) {
    if (!has(exact.value.id)) emit("toggle", exact.value.id, true);
    query.value = "";
  } else create();
}

/**
 * Keys typed in the field stay in it: the menu would otherwise jump to an item starting with that
 * letter. Esc still closes the menu and the arrows still move into the list.
 */
function onKeydown(event: KeyboardEvent) {
  if (event.key === "Escape" || event.key === "ArrowDown" || event.key === "ArrowUp" || event.key === "Tab") return;
  event.stopPropagation();
  if (event.key === "Enter") {
    event.preventDefault();
    onEnter(event);
  }
}
</script>

<template>
  <DropdownMenu :open="open" @update:open="onOpen">
    <DropdownMenuTrigger as-child :disabled="disabled">
      <slot />
    </DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="w-60" data-testid="label-menu" @open-auto-focus="focusField">
      <DropdownMenuLabel>Labels</DropdownMenuLabel>
      <input
        v-if="options.length || canCreate"
        ref="field"
        v-model="query"
        :maxlength="LABEL_MAX_NAME"
        :placeholder="canCreate ? 'Find or create a label' : 'Find a label'"
        aria-label="Find or create a label"
        class="mx-1 mb-1 h-8 w-[calc(100%-0.5rem)] rounded-md border border-input bg-transparent px-2 text-sm outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/80"
        data-testid="label-search"
        @keydown="onKeydown"
      />
      <DropdownMenuSeparator />
      <p v-if="!options.length && !offerCreate" class="px-2 py-1.5 text-sm text-muted-foreground" data-testid="label-menu-empty">
        <template v-if="canCreate">This board has no labels yet. Type a name to create one.</template>
        <template v-else>This board has no labels yet.</template>
      </p>
      <p v-else-if="options.length && !shown.length && !offerCreate" class="px-2 py-1.5 text-sm text-muted-foreground">
        No label matches.
      </p>
      <DropdownMenuCheckboxItem
        v-for="label in shown"
        :key="label.id"
        :model-value="state(label.id)"
        :data-testid="`label-option-${label.name}`"
        @select="(event: Event) => !partly && event.preventDefault()"
        @update:model-value="(on: boolean) => emit('toggle', label.id, on)"
      >
        <span :class="['size-2.5 shrink-0 rounded-full', LABEL_SWATCH_CLASSES[label.color]]" aria-hidden="true" />
        <span class="truncate">{{ label.name }}</span>
      </DropdownMenuCheckboxItem>
      <DropdownMenuItem v-if="offerCreate" data-testid="label-create" @select="create">
        <Plus /> <span class="truncate">Create label "{{ typed }}"</span>
      </DropdownMenuItem>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
