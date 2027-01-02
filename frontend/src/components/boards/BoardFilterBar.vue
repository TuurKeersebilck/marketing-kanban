<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, useTemplateRef, watch } from "vue";
import { BookmarkPlus, ChevronDown, Search, X } from "@lucide/vue";
import SavedFiltersMenu from "./SavedFiltersMenu.vue";
import { Input } from "@/components/ui/input";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { MAX_QUERY_LENGTH, ME, NONE, NO_FILTERS, activeFilterCount, filterChip, toggleFilter, type Filters, type Key as FilterKey } from "@/lib/filters";
import { LABEL_SWATCH_CLASSES, type Label } from "@/services/labels";
import { TICKET_PRIORITIES, type UserRef } from "@/services/tickets";

const props = defineProps<{
  filters: Filters;
  /** People to filter by: who can be assigned, plus anyone still assigned on the board. */
  people: UserRef[];
  labels: Label[];
  /** On a page with several boards (the calendar, #256): the boards to choose from, instead of one board's labels and the due date. */
  boards?: { id: string; name: string }[];
  /** Who is looking: left out of the people list, "Assigned to me" covers them. */
  userId?: string;
  /** With saved filters (#261), which are of one board: the board, and what leaves out labels and people that are gone. */
  saved?: { boardId: string; prune: (filters: Filters) => Filters };
}>();
const emit = defineEmits<{ change: [filters: Filters] }>();

type Key = FilterKey;
type Option = { value: string; label: string; swatch?: string };

const searchLabel = computed(() => (props.boards ? "Search in these tickets" : "Search this board"));
const allMenus = computed<{ key: Key; title: string; options: Option[]; empty?: string }[]>(() => [
  {
    key: "assignee",
    title: "Assignee",
    options: [
      ...props.people.filter((p) => p.id !== props.userId).map((p) => ({ value: p.id, label: p.displayName })),
      { value: NONE, label: "Unassigned" },
    ],
  },
  { key: "board", title: "Board", options: (props.boards ?? []).map((b) => ({ value: b.id, label: b.name })) },
  {
    key: "label",
    title: "Label",
    options: props.labels.map((l) => ({ value: l.id, label: l.name, swatch: LABEL_SWATCH_CLASSES[l.color] })),
    empty: "This board has no labels.",
  },
  {
    key: "priority",
    title: "Priority",
    options: [...[...TICKET_PRIORITIES].reverse().map((p) => ({ value: p, label: p })), { value: NONE, label: "No priority" }],
  },
  {
    key: "due",
    title: "Due",
    options: [
      { value: "overdue", label: "Overdue" },
      { value: "week", label: "This week" },
      { value: NONE, label: "No due date" },
    ],
  },
]);
const menus = computed(() =>
  allMenus.value.filter((m) => {
    if (m.key === "board") return (props.boards?.length ?? 0) > 1;
    return !props.boards || (m.key !== "label" && m.key !== "due");
  }),
);

const has = (key: Key, value: string) => (props.filters[key] as string[]).includes(value);
const set = (key: Key, value: string, on: boolean) => emit("change", toggleFilter(props.filters, key, value, on));
/** In a menu's button: how many of its choices are on ("Me" is counted on its own button). */
const countIn = (key: Key) => (props.filters[key] as string[]).filter((v) => !(key === "assignee" && v === ME)).length;
const count = computed(() => activeFilterCount(props.filters));
const mine = computed(() => has("assignee", ME));

/** The search box: the address follows a moment after typing stops; a change from outside (Clear) shows at once. */
const text = ref(props.filters.q);
/** What this box sent last: the address echoing it back must not overwrite what was typed since. */
let sent = props.filters.q;
watch(() => props.filters.q, (q) => {
  if (q === sent) return;
  sent = q; // from outside (Clear, a link): show it
  if (q !== text.value.trim()) text.value = q;
});
let timer: ReturnType<typeof setTimeout> | undefined;
function onType(value: string | number) {
  text.value = String(value);
  clearTimeout(timer);
  timer = setTimeout(flush, 250);
}
function flush() {
  clearTimeout(timer);
  const q = text.value.trim().slice(0, MAX_QUERY_LENGTH);
  if (q === props.filters.q) return;
  sent = q;
  emit("change", { ...props.filters, q });
}
onBeforeUnmount(() => clearTimeout(timer));

const searchBox = useTemplateRef<InstanceType<typeof Input>>("searchBox");
const savedMenu = useTemplateRef<InstanceType<typeof SavedFiltersMenu>>("savedMenu");
async function save(event: MouseEvent) {
  const button = event.currentTarget as HTMLElement;
  flush(); // typed just now: it belongs to what is saved
  await nextTick();
  if (count.value) savedMenu.value?.openSave(button); // the words were the only filter, and just emptied
}
</script>

<template>
  <div class="flex flex-wrap items-center gap-1 px-4 pt-3 sm:px-6" role="group" aria-label="Filters" data-testid="filter-bar">
    <!-- Secondary to the board: borderless chips that only take colour (the highlighter) when they filter. -->
    <div class="relative w-full sm:mr-1 sm:w-56">
      <Search class="pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground" />
      <Input
        ref="searchBox"
        :model-value="text"
        type="search"
        :placeholder="searchLabel"
        :aria-label="searchLabel"
        :maxlength="MAX_QUERY_LENGTH"
        :class="['h-8 pl-8 shadow-none', text && 'border-ring/70']"
        data-testid="filter-search"
        @update:model-value="onType"
        @keydown.enter.prevent="flush"
      />
    </div>
    <!-- One line that scrolls sideways on a phone (#36), wrapping with the search from sm up. -->
    <div class="scrollbar-hidden -mx-4 flex w-[calc(100%+2rem)] gap-1 overflow-x-auto px-4 pt-1 *:shrink-0 sm:contents">
      <SavedFiltersMenu v-if="saved" ref="savedMenu" :board-id="saved.boardId" :filters="filters" :prune="saved.prune" @change="emit('change', $event)" @empty="searchBox?.$el.focus()" />
      <Button
        size="sm"
        variant="ghost"
        :class="filterChip(mine)"
        :aria-pressed="mine"
        data-testid="filter-mine"
        @click="set('assignee', ME, !mine)"
      >
        Assigned to me
      </Button>
      <DropdownMenu v-for="m in menus" :key="m.key">
        <DropdownMenuTrigger as-child>
          <Button size="sm" variant="ghost" :class="filterChip(countIn(m.key) > 0)" :data-testid="`filter-${m.key}`">
            {{ m.title }}
            <span
              v-if="countIn(m.key)"
              class="-mr-0.5 rounded-full bg-highlight-foreground px-1.5 text-[11px] leading-[18px] font-semibold text-highlight tabular-nums"
            >{{ countIn(m.key) }}</span>
            <ChevronDown class="size-3.5 opacity-60" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="start" class="max-h-80 w-56 overflow-y-auto" :data-testid="`filter-menu-${m.key}`">
          <p v-if="!m.options.length" class="px-2 py-1.5 text-sm text-muted-foreground">{{ m.empty }}</p>
          <template v-for="(o, i) in m.options" :key="o.value">
            <DropdownMenuSeparator v-if="o.value === NONE && i > 0" />
            <DropdownMenuCheckboxItem
              :model-value="has(m.key, o.value)"
              :data-testid="`filter-option-${m.key}-${o.label}`"
              @select.prevent
              @update:model-value="(on: boolean) => set(m.key, o.value, on)"
            >
              <span v-if="o.swatch" :class="['size-2.5 shrink-0 rounded-full', o.swatch]" aria-hidden="true" />
              <span class="truncate">{{ o.label }}</span>
            </DropdownMenuCheckboxItem>
          </template>
        </DropdownMenuContent>
      </DropdownMenu>
      <Button
        v-if="count && saved && !savedMenu?.isSaved"
        size="sm"
        variant="ghost"
        class="h-8 px-2 text-muted-foreground hover:text-foreground"
        data-testid="filter-save"
        @click="save"
      >
        <BookmarkPlus class="size-4" /> Save
      </Button>
      <Button
        v-if="count"
        size="sm"
        variant="ghost"
        class="h-8 px-2 text-muted-foreground hover:text-foreground"
        data-testid="filter-clear"
        @click="emit('change', NO_FILTERS)"
      >
        <X class="size-4" /> Clear {{ count }} {{ count === 1 ? "filter" : "filters" }}
      </Button>
    </div>
  </div>
</template>
