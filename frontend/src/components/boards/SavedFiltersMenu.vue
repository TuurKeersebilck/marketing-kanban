<script setup lang="ts">
import { computed, nextTick, ref, useId, useTemplateRef, watch } from "vue";
import { useQuery } from "@tanstack/vue-query";
import { Bookmark, ChevronDown, Loader2, Pencil, Settings2, Trash2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuSeparator, DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { NO_FILTERS, activeFilterCount, filterChip, filtersFromText, filtersToText, sameChoices, type Filters } from "@/lib/filters";
import { queryClient } from "@/lib/queryClient";
import { SAVED_FILTER_MAX_NAME, savedFilterService, savedFiltersQuery, type SavedFilter } from "@/services/savedFilters";

/**
 * Someone's saved filters of a board (#261), in the filter bar: one click turns one on in place of the filters that are on
 * now. Saving under a name that exists updates that one, so changing a saved filter is: turn it on, change it, Save.
 */
const props = defineProps<{
  boardId: string;
  filters: Filters;
  /** Leaves out labels and people that are gone, like for a shared link. */
  prune: (filters: Filters) => Filters;
}>();
const emit = defineEmits<{
  change: [filters: Filters];
  /** The last one is deleted, and the button the focus would go back to with it. */
  empty: [];
}>();

const toast = useAppToast();
const query = useQuery(computed(() => savedFiltersQuery(props.boardId)), queryClient);
const saved = computed(() => query.data.value ?? []);
const rows = computed(() => saved.value.map((s) => ({ ...s, filters: props.prune(filtersFromText(s.query)) })));
const active = computed(() => (activeFilterCount(props.filters) ? rows.value.find((r) => sameChoices(r.filters, props.filters)) : undefined));
/** By name, as the server answers them. */
function keep(list: SavedFilter[], boardId: string) {
  queryClient.setQueryData(savedFiltersQuery(boardId).queryKey, [...list].sort((a, b) => a.name.localeCompare(b.name)));
}

/** After a refusal: it was made, renamed or deleted on another device, so trying again on this list would fail the same way. */
const lookAgain = () => void query.refetch();

/** The one that was on last, while filters are on: what Save most likely is about. */
const last = ref<string | null>(null);
watch([active, () => activeFilterCount(props.filters), () => props.boardId], ([now, count, board], [, , before]) => {
  if (now) last.value = now.id;
  else if (!count || board !== before) last.value = null;
}, { immediate: true });

function toggle(row: (typeof rows.value)[number]) {
  if (row.id === active.value?.id) return emit("change", NO_FILTERS);
  if (!activeFilterCount(row.filters)) toast.info(`Nothing left of "${row.name}"`, "Its labels or people are gone from this board, so you see every ticket.");
  emit("change", row.filters);
}

const chip = useTemplateRef<InstanceType<typeof Button>>("chip");
/** The Save button, which is gone once the filters are saved; none for a window opened from the menu. */
let opener: HTMLElement | null = null;
/** Back to where it was opened, or to the menu. The focus is still in the window here. */
function onDialogClosed(event: Event) {
  event.preventDefault();
  setTimeout(() => {
    if (opener?.isConnected) opener.focus();
    else if (chip.value) (chip.value.$el as HTMLElement).focus();
    else emit("empty");
  });
}

// Save
const nameId = useId();
const nameField = useTemplateRef<InstanceType<typeof Input>>("nameField");
const saving = ref(false);
const name = ref("");
const touched = ref(false);
const existing = computed(() => saved.value.find((s) => s.name.toUpperCase() === name.value.trim().toUpperCase()));
const { execute: send, loading: sending, error: sendError } = useApiCall((boardId: string, text: string, to?: SavedFilter) =>
  to ? savedFilterService.update(boardId, to.id, { query: text }) : savedFilterService.create(boardId, name.value.trim(), text));
const nameError = computed(() => {
  if (touched.value && !name.value.trim()) return "Enter a name.";
  return sendError.value ? (Object.values(sendError.value.fieldErrors)[0]?.[0] ?? sendError.value.message) : null;
});
function openSave(from: HTMLElement) {
  opener = from;
  name.value = saved.value.find((s) => s.id === last.value)?.name ?? "";
  touched.value = false;
  sendError.value = null;
  saving.value = true;
}
/** Selected, so typing a new name replaces the one it suggests. */
function focusName(event: Event) {
  event.preventDefault();
  const el = nameField.value?.$el as HTMLInputElement | undefined;
  el?.focus();
  el?.select();
}
async function save() {
  touched.value = true;
  if (sending.value || !name.value.trim()) return;
  const [boardId, to] = [props.boardId, existing.value];
  const result = await send(boardId, filtersToText(props.filters), to);
  if (!result) return lookAgain();
  keep([...saved.value.filter((s) => s.id !== result.id), result], boardId);
  saving.value = false;
  toast.success(to ? `"${result.name}" updated` : `"${result.name}" saved`);
}

// Rename and delete
const managing = ref(false);
let manageNext = false;
/** The menu gives the focus back to its button when it closes: open the dialog after that. */
function onMenuClosed(event: Event) {
  if (!manageNext) return;
  manageNext = false;
  event.preventDefault();
  opener = editing.value = null;
  managing.value = true;
}
const list = useTemplateRef<HTMLElement>("list");
watch(() => query.data.value?.length, (left) => {
  if (left === 0) managing.value = false; // the last one is gone, here or on another device
});
const editing = ref<{ id: string; what: "rename" | "delete" } | null>(null);
const newName = ref("");
const { execute: rename, loading: renaming, error: renameError } = useApiCall((boardId: string, id: string, to: string) => savedFilterService.update(boardId, id, { name: to }));
const { execute: remove, loading: removing } = useApiCall(async (boardId: string, id: string) => {
  await savedFilterService.remove(boardId, id);
  return true;
}, { errorToast: true });
const renameMessage = computed(() => renameError.value && (renameError.value.fieldErrors.name?.[0] ?? renameError.value.message));

async function focusIn(selector: string) {
  await nextTick();
  const el = list.value?.querySelector<HTMLElement>(selector);
  el?.focus();
  if (el instanceof HTMLInputElement) el.select();
}
function edit(row: SavedFilter, what: "rename" | "delete") {
  newName.value = row.name;
  renameError.value = null;
  editing.value = { id: row.id, what };
  void focusIn("[data-first]");
}
function stopEditing() {
  const was = editing.value;
  editing.value = null;
  if (was) void focusIn(`[data-row="${was.id}"] [data-${was.what}]`);
}
async function submitRename(row: SavedFilter) {
  const to = newName.value.trim();
  if (renaming.value || !to) return;
  if (to === row.name) return stopEditing();
  const boardId = props.boardId;
  const result = await rename(boardId, row.id, to);
  if (!result) return lookAgain();
  keep(saved.value.map((s) => (s.id === result.id ? result : s)), boardId);
  stopEditing();
}
async function submitDelete(row: SavedFilter) {
  if (removing.value) return;
  const boardId = props.boardId;
  if (!(await remove(boardId, row.id))) return lookAgain();
  keep(saved.value.filter((s) => s.id !== row.id), boardId);
  editing.value = null;
  if (saved.value.length) void focusIn("button");
}

defineExpose({ openSave, isSaved: computed(() => !!active.value) });
</script>

<template>
  <DropdownMenu v-if="rows.length || query.isError.value">
    <DropdownMenuTrigger as-child>
      <Button ref="chip" size="sm" variant="ghost" :class="filterChip(!!active)" :aria-label="active ? `Saved filters: ${active.name}` : undefined" data-testid="saved-filters">
        <Bookmark class="size-3.5 opacity-70" />
        <span class="max-w-40 truncate">{{ active?.name ?? "Saved" }}</span>
        <ChevronDown class="size-3.5 opacity-60" />
      </Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="max-h-96 w-64 overflow-y-auto" data-testid="saved-filters-menu" @close-auto-focus="onMenuClosed">
      <DropdownMenuItem v-if="!rows.length" data-testid="saved-filters-retry" @select.prevent="query.refetch()">Couldn't load your saved filters. Try again</DropdownMenuItem>
      <DropdownMenuRadioGroup :model-value="active?.id ?? ''">
        <DropdownMenuRadioItem v-for="row in rows" :key="row.id" :value="row.id" :data-testid="`saved-filter-${row.name}`" @select="toggle(row)">
          <span class="truncate" :title="row.name">{{ row.name }}</span>
        </DropdownMenuRadioItem>
      </DropdownMenuRadioGroup>
      <template v-if="rows.length">
        <DropdownMenuSeparator />
        <DropdownMenuItem data-testid="saved-filters-manage" @select="manageNext = true"><Settings2 /> Rename or delete</DropdownMenuItem>
      </template>
    </DropdownMenuContent>
  </DropdownMenu>

  <Dialog v-model:open="saving">
    <DialogContent class="sm:max-w-md" data-testid="save-filter-dialog" @open-auto-focus="focusName" @close-auto-focus="onDialogClosed">
      <DialogHeader>
        <DialogTitle>Save these filters</DialogTitle>
        <DialogDescription>Turn them on again with one click, on any device. Only you see them, on this board.</DialogDescription>
      </DialogHeader>
      <form class="flex flex-col gap-5" novalidate @submit.prevent="save">
        <div class="flex flex-col gap-1.5">
          <Label :for="nameId">Name</Label>
          <Input
            :id="nameId" ref="nameField" v-model="name" autocomplete="off" :maxlength="SAVED_FILTER_MAX_NAME" placeholder="My urgent tickets"
            :aria-invalid="!!nameError" :aria-describedby="`${nameId}-note`" data-testid="save-filter-name" @input="sendError = null"
          />
          <p :id="`${nameId}-note`" class="text-xs" :class="nameError ? 'text-destructive' : 'text-muted-foreground'" aria-live="polite" data-testid="save-filter-note">
            <template v-if="nameError">{{ nameError }}</template>
            <template v-else-if="existing">This replaces the filters you saved as "{{ existing.name }}". To keep those, type another name.</template>
          </p>
        </div>
        <DialogFooter>
          <Button type="button" variant="outline" @click="saving = false">Cancel</Button>
          <Button type="submit" variant="highlight" class="aria-disabled:opacity-50" :aria-disabled="sending" data-testid="save-filter-submit">
            <Loader2 v-if="sending" class="size-4 animate-spin" /> {{ existing ? "Update" : "Save" }}
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>

  <Dialog v-model:open="managing">
    <DialogContent class="sm:max-w-md" data-testid="manage-filters-dialog" @close-auto-focus="onDialogClosed">
      <DialogHeader>
        <DialogTitle>Your saved filters</DialogTitle>
        <DialogDescription>To change what one shows, turn it on, change the filters and choose Save.</DialogDescription>
      </DialogHeader>
      <ul ref="list" class="-mx-1 flex max-h-[50vh] flex-col divide-y overflow-y-auto px-1">
        <li v-for="row in rows" :key="row.id" :data-row="row.id" class="py-1.5" data-testid="manage-filter">
          <form v-if="editing?.id === row.id && editing.what === 'rename'" class="flex flex-col gap-1.5" novalidate @submit.prevent="submitRename(row)" @keydown.esc.stop.prevent="stopEditing">
            <div class="flex items-center gap-2">
              <Input
                v-model="newName" class="h-8" autocomplete="off" :maxlength="SAVED_FILTER_MAX_NAME" :aria-label="`New name for ${row.name}`" :aria-invalid="!!renameMessage"
                data-first data-testid="rename-filter-name" @input="renameError = null"
              />
              <Button type="button" variant="ghost" size="sm" @click="stopEditing">Cancel</Button>
              <Button type="submit" variant="highlight" size="sm" class="aria-disabled:opacity-50" :aria-disabled="renaming || !newName.trim()" data-testid="rename-filter-submit">Save</Button>
            </div>
            <p v-if="renameMessage" role="alert" class="text-xs text-destructive">{{ renameMessage }}</p>
          </form>
          <div v-else-if="editing?.id === row.id" class="flex items-center gap-2" role="group" :aria-label="`Delete ${row.name}?`" @keydown.esc.stop.prevent="stopEditing">
            <span class="min-w-0 flex-1 truncate text-sm">Delete "{{ row.name }}"?</span>
            <Button variant="ghost" size="sm" data-first @click="stopEditing">Cancel</Button>
            <Button variant="destructive" size="sm" class="aria-disabled:opacity-50" :aria-disabled="removing" data-testid="delete-filter-confirm" @click="submitDelete(row)">Delete</Button>
          </div>
          <div v-else class="flex items-center gap-1">
            <span class="min-w-0 flex-1 truncate text-sm" :title="row.name">{{ row.name }}</span>
            <Button variant="ghost" size="icon" class="size-8 text-muted-foreground" :aria-label="`Rename ${row.name}`" data-rename @click="edit(row, 'rename')"><Pencil class="size-4" /></Button>
            <Button variant="ghost" size="icon" class="size-8 text-muted-foreground hover:text-destructive" :aria-label="`Delete ${row.name}`" data-delete @click="edit(row, 'delete')"><Trash2 class="size-4" /></Button>
          </div>
        </li>
      </ul>
    </DialogContent>
  </Dialog>
</template>
