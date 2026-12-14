<script setup lang="ts">
import { ArchiveRestore, Loader2, Trash2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import LabelChips from "@/components/tickets/LabelChips.vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import type { ColumnCategory } from "@/services/boards";
import type { Ticket } from "@/services/tickets";

defineProps<{
  ticket: Ticket;
  /** The column it goes back to. */
  columnName: string;
  /** That column's category, for its status glyph. */
  columnCategory?: ColumnCategory;
  canRestore: boolean;
  canDelete: boolean;
  busy?: boolean;
}>();
defineEmits<{ open: []; restore: []; delete: [] }>();

const archivedOn = (ticket: Ticket) =>
  ticket.archivedAt
    ? new Date(ticket.archivedAt).toLocaleDateString(undefined, { day: "numeric", month: "short", year: "numeric" })
    : "";
</script>

<template>
  <div
    class="flex items-center gap-1 pr-2 text-sm transition-colors hover:bg-foreground/[0.025] dark:hover:bg-white/[0.03]"
    :data-testid="`archived-${ticket.key}`"
  >
    <!-- A row in the archived list (the list is the card, rows are divided by rules): where it goes back
      to, with its status glyph, and when it was archived. -->
    <button
      type="button"
      class="flex min-w-0 flex-1 flex-wrap items-center gap-x-3 gap-y-1 rounded-md px-3 py-3 text-left focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none sm:flex-nowrap"
      @click="$emit('open')"
    >
      <span class="w-16 shrink-0 font-mono text-[11px] tracking-tight text-muted-foreground">{{ ticket.key }}</span>
      <span class="min-w-0 flex-1 truncate font-medium text-foreground/85 max-sm:basis-[calc(100%-4.75rem)]">{{ ticket.title }}</span>
      <span class="hidden max-w-60 overflow-hidden md:block"><LabelChips :labels="ticket.labels" /></span>
      <span class="flex shrink-0 items-center gap-1.5 text-xs whitespace-nowrap text-muted-foreground max-sm:w-full max-sm:pl-[4.75rem]">
        <StatusGlyph v-if="columnCategory" :category="columnCategory" class="size-3" />
        {{ columnName }}<template v-if="ticket.archivedAt"><span aria-hidden="true">·</span><span class="tabular-nums">archived {{ archivedOn(ticket) }}</span></template>
      </span>
    </button>
    <Button
      v-if="canRestore"
      variant="ghost"
      size="sm"
      class="text-muted-foreground hover:text-foreground"
      :disabled="busy"
      :aria-label="`Restore ${ticket.key}`"
      data-testid="archived-restore"
      @click="$emit('restore')"
    >
      <Loader2 v-if="busy" class="size-4 animate-spin" />
      <ArchiveRestore v-else class="size-4" />
      <span class="hidden sm:inline">Restore</span>
    </Button>
    <Button
      v-if="canDelete"
      variant="ghost"
      size="icon-sm"
      class="text-muted-foreground hover:bg-destructive/10 hover:text-destructive"
      :disabled="busy"
      :aria-label="`Delete ${ticket.key}`"
      data-testid="archived-delete"
      @click="$emit('delete')"
    >
      <Trash2 class="size-4" />
    </Button>
  </div>
</template>
