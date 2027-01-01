<script setup lang="ts">
import { computed, ref, useTemplateRef, watch } from "vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import SelectBox from "@/components/tickets/SelectBox.vue";
import ShowMore from "@/components/tickets/ShowMore.vue";
import TicketRow from "@/components/tickets/TicketRow.vue";
import type { TicketAction } from "@/components/tickets/TicketActionsMenu.vue";
import { useGrowingList } from "@/composables/useGrowingList";
import { checkedState } from "@/composables/useSelection";
import type { Column } from "@/services/boards";
import type { Ticket } from "@/services/tickets";

/**
 * The board as a list (#257): the same tickets, a row each under their column. Drawn from the top, more on scrolling (#269).
 */
const props = defineProps<{
  columns: Column[];
  /** Of these columns, in board order. */
  tickets: Ticket[];
  /** Shows the boxes. */
  canSelect: boolean;
  selected: ReadonlySet<string>;
  timeZone?: string;
  actions?: TicketAction[];
  busy?: ReadonlySet<string>;
}>();
const emit = defineEmits<{
  open: [ticket: Ticket];
  toggle: [ticket: Ticket, range: boolean];
  /** Everything in a column, also what isn't drawn yet. */
  toggleAll: [ids: string[]];
  duplicate: [ticket: Ticket];
  archive: [ticket: Ticket];
}>();

const end = useTemplateRef<InstanceType<typeof ShowMore>>("end");
const all = ref<Ticket[]>([]);
watch(() => props.tickets, (tickets) => (all.value = tickets), { immediate: true });
const { shown, hidden, more } = useGrowingList(all, () => end.value?.$el ?? null, { first: 40, step: 40 });

/** The columns up to where the drawing stopped: a later one would stand right under half of this one. */
const sections = computed(() => {
  const result: { column: Column; rows: Ticket[]; ids: string[] }[] = [];
  for (const column of props.columns) {
    const ids = props.tickets.filter((t) => t.columnId === column.id).map((t) => t.id);
    const rows = shown.value.filter((t) => t.columnId === column.id);
    if (ids.length && !rows.length) break;
    result.push({ column, rows, ids });
    if (rows.length < ids.length) break;
  }
  return result;
});
</script>

<template>
  <div class="flex max-w-5xl flex-col pt-1.5" data-testid="ticket-list">
    <section v-for="{ column, rows, ids } in sections" :key="column.id" class="pb-5" :aria-labelledby="`list-${column.id}`" :data-testid="`list-${column.name}`">
      <!-- A bit wider than the card: its edge and shadow would show next to the name while it scrolls by. -->
      <div class="sticky top-0 z-10 -mx-2 flex min-h-10 items-center gap-2 bg-background px-5 text-sm">
        <SelectBox
          v-if="canSelect && ids.length"
          class="mr-1"
          :checked="checkedState(ids, selected)"
          :label="`Select everything in ${column.name}`"
          data-testid="select-all"
          @toggle="emit('toggleAll', ids)"
        />
        <StatusGlyph :category="column.category" />
        <h3 :id="`list-${column.id}`" class="min-w-0 truncate font-semibold tracking-[-0.005em]">{{ column.name }}</h3>
        <span class="count-pill">{{ ids.length }}</span>
      </div>
      <ol v-if="rows.length" class="list-card flex flex-col">
        <li v-for="ticket in rows" :key="ticket.id">
          <TicketRow
            :ticket="ticket"
            :time-zone="timeZone"
            :done="column.category === 'Done'"
            :can-select="canSelect"
            :selected="selected.has(ticket.id)"
            :actions="actions"
            :busy="busy?.has(ticket.id)"
            :data-testid="`list-${ticket.key}`"
            @open="emit('open', ticket)"
            @select="(range) => emit('toggle', ticket, range)"
            @duplicate="emit('duplicate', ticket)"
            @archive="emit('archive', ticket)"
          />
        </li>
      </ol>
      <p v-else class="px-3 text-xs text-muted-foreground">No tickets</p>
    </section>
    <ShowMore v-if="hidden" ref="end" :hidden="hidden" @more="more" />
  </div>
</template>
