<script setup lang="ts">
import { ArchiveRestore, Loader2, Trash2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import LabelChips from "@/components/tickets/LabelChips.vue";
import type { Ticket } from "@/services/tickets";

defineProps<{
  ticket: Ticket;
  /** The column it goes back to. */
  columnName: string;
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
  <div class="flex items-center gap-1 rounded-lg border bg-card pr-2 text-sm shadow-xs" :data-testid="`archived-${ticket.key}`">
    <button
      type="button"
      class="flex min-w-0 flex-1 items-center gap-3 rounded-md px-3 py-2.5 text-left focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
      @click="$emit('open')"
    >
      <span class="w-16 shrink-0 font-mono text-xs text-muted-foreground">{{ ticket.key }}</span>
      <span class="min-w-0 flex-1 truncate">{{ ticket.title }}</span>
      <span class="hidden max-w-60 overflow-hidden md:block"><LabelChips :labels="ticket.labels" /></span>
      <span class="hidden shrink-0 text-xs text-muted-foreground sm:inline">
        {{ columnName }}<template v-if="ticket.archivedAt"> · archived {{ archivedOn(ticket) }}</template>
      </span>
    </button>
    <Button
      v-if="canRestore"
      variant="ghost"
      size="sm"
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
      size="sm"
      class="text-destructive hover:text-destructive"
      :disabled="busy"
      :aria-label="`Delete ${ticket.key}`"
      data-testid="archived-delete"
      @click="$emit('delete')"
    >
      <Trash2 class="size-4" />
    </Button>
  </div>
</template>
