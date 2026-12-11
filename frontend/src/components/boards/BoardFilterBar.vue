<script setup lang="ts">
import { computed } from "vue";
import { ChevronDown, X } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { ME, NONE, activeFilterCount, toggleFilter, type Filters } from "@/lib/filters";
import { LABEL_SWATCH_CLASSES, type Label } from "@/services/labels";
import { TICKET_PRIORITIES, type UserRef } from "@/services/tickets";

const props = defineProps<{
  filters: Filters;
  /** People to filter by: who can be assigned, plus anyone still assigned on the board. */
  people: UserRef[];
  labels: Label[];
  /** Who is looking: left out of the people list, "Assigned to me" covers them. */
  userId?: string;
}>();
const emit = defineEmits<{ change: [filters: Filters] }>();

type Key = keyof Filters;
type Option = { value: string; label: string; swatch?: string };

const menus = computed<{ key: Key; title: string; options: Option[]; empty?: string }[]>(() => [
  {
    key: "assignee",
    title: "Assignee",
    options: [
      ...props.people.filter((p) => p.id !== props.userId).map((p) => ({ value: p.id, label: p.displayName })),
      { value: NONE, label: "Unassigned" },
    ],
  },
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

const has = (key: Key, value: string) => (props.filters[key] as string[]).includes(value);
const set = (key: Key, value: string, on: boolean) => emit("change", toggleFilter(props.filters, key, value, on));
/** In a menu's button: how many of its choices are on ("Me" is counted on its own button). */
const countIn = (key: Key) => (props.filters[key] as string[]).filter((v) => !(key === "assignee" && v === ME)).length;
const count = computed(() => activeFilterCount(props.filters));
const mine = computed(() => has("assignee", ME));
</script>

<template>
  <div class="flex flex-wrap items-center gap-1.5 px-4 pt-3 sm:px-6" role="group" aria-label="Filters" data-testid="filter-bar">
    <Button
      size="sm"
      :variant="mine ? 'secondary' : 'outline'"
      :aria-pressed="mine"
      data-testid="filter-mine"
      @click="set('assignee', ME, !mine)"
    >
      Assigned to me
    </Button>
    <DropdownMenu v-for="m in menus" :key="m.key">
      <DropdownMenuTrigger as-child>
        <Button size="sm" :variant="countIn(m.key) ? 'secondary' : 'outline'" :data-testid="`filter-${m.key}`">
          {{ m.title }}
          <span v-if="countIn(m.key)" class="rounded bg-primary px-1 text-xs text-primary-foreground tabular-nums">{{ countIn(m.key) }}</span>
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
      v-if="count"
      size="sm"
      variant="ghost"
      data-testid="filter-clear"
      @click="emit('change', { assignee: [], label: [], priority: [], due: [] })"
    >
      <X class="size-4" /> Clear {{ count }} {{ count === 1 ? "filter" : "filters" }}
    </Button>
  </div>
</template>
