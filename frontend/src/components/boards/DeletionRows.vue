<script setup lang="ts">
import { FileText, LayoutTemplate, Loader2, MessageSquare, Paperclip, Repeat, SlidersHorizontal, Tag, Trash2, Undo2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { deletionName, deletionTimeLeft, describeDeletion } from "@/lib/deletions";
import { fullDateTime, relativeTime } from "@/lib/relativeTime";
import type { DeletedKind, Deletion } from "@/services/deletions";

/** What was deleted on the board in the last 30 days (#231), to restore it or to delete it for good. */
defineProps<{
  rows: Deletion[];
  /** Ids with a restore or removal running. */
  busy: Set<string>;
}>();
defineEmits<{ restore: [row: Deletion]; remove: [row: Deletion] }>();

const ICONS: Record<DeletedKind, typeof Tag> = {
  Ticket: FileText, Comment: MessageSquare, Attachment: Paperclip, Label: Tag, Field: SlidersHorizontal, RecurringTicket: Repeat, Template: LayoutTemplate,
};
</script>

<template>
  <ul class="list-card">
    <li
      v-for="row in rows"
      :key="row.id"
      class="flex flex-col gap-2 px-4 py-3 text-sm sm:flex-row sm:items-center sm:gap-4"
      :data-testid="`deletion-${row.kind}`"
    >
      <div class="flex min-w-0 flex-1 items-start gap-3">
        <component :is="ICONS[row.kind] ?? Trash2" class="mt-0.5 size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
        <div class="min-w-0 flex-1">
          <p class="line-clamp-2 font-medium wrap-anywhere">
            <span v-if="row.kind === 'Ticket'" class="mr-2 font-mono text-[11px] font-normal tracking-tight text-muted-foreground">{{ row.ticketKey }}</span>{{ row.name || "(no text)" }}
          </p>
          <p class="mt-0.5 text-xs text-muted-foreground">
            {{ describeDeletion(row) }} · deleted by {{ row.deletedBy.displayName }}
            <time :datetime="row.deletedAt" :title="fullDateTime(row.deletedAt)">{{ relativeTime(row.deletedAt) }}</time>
          </p>
          <p v-if="row.ticketDeleted" class="mt-0.5 text-xs text-muted-foreground" data-testid="deletion-ticket-first">
            {{ row.ticketKey }} is deleted too. Restore that first.
          </p>
        </div>
      </div>
      <div class="flex items-center gap-1 max-sm:pl-7">
        <span class="w-24 text-xs whitespace-nowrap text-muted-foreground tabular-nums max-sm:mr-auto sm:text-right" :title="`Deleted for good on ${fullDateTime(row.goneAt)}`">
          {{ deletionTimeLeft(row.goneAt) }}
        </span>
        <Button
          variant="ghost"
          size="sm"
          class="aria-disabled:opacity-50"
          :disabled="row.ticketDeleted"
          :aria-disabled="busy.has(row.id)"
          :data-deletion="row.id"
          :aria-label="`Restore ${deletionName(row)}`"
          data-testid="deletion-restore"
          @click="$emit('restore', row)"
        >
          <Loader2 v-if="busy.has(row.id)" class="size-4 animate-spin" />
          <Undo2 v-else class="size-4" />
          Restore
        </Button>
        <Button
          variant="ghost"
          size="icon-sm"
          class="text-muted-foreground hover:bg-destructive/10 hover:text-destructive aria-disabled:opacity-50"
          :aria-disabled="busy.has(row.id)"
          :aria-label="`Delete ${deletionName(row)} for good`"
          data-testid="deletion-remove"
          @click="$emit('remove', row)"
        >
          <Trash2 class="size-4" />
        </Button>
      </div>
    </li>
  </ul>
</template>
