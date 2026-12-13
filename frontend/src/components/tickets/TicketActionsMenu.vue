<script lang="ts">
/** What a card or backlog row offers in its quick menu (#145). */
export type TicketAction = "backlog" | "archive";

/**
 * Right-click on a card or row: opens its ⋯ menu instead of the browser's. Not for a long press on a
 * touch screen, which starts a drag. Where the browser fires `contextmenu` with the button still down
 * (macOS, Linux; also Ctrl+click), the menu opens on the release: opened at once, that release would
 * land on a menu item and pick it (Reka selects on pointerup).
 */
export function openOnContextMenu(event: MouseEvent, open: () => void) {
  if ((event as PointerEvent).pointerType === "touch") return;
  event.preventDefault();
  if (event.buttons) window.addEventListener("pointerup", () => open(), { once: true, capture: true });
  else open();
}
</script>

<script setup lang="ts">
import { Archive, Ellipsis, Inbox, Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";

/**
 * The ⋯ menu on a card or backlog row: the quick actions, without opening the panel. Shown on hover
 * with a mouse (the parent is a `group`), always on touch screens, and while open. The parent opens
 * it on right-click through `open`.
 */
defineProps<{
  ticketKey: string;
  actions: TicketAction[];
  /** An action on this ticket is running: spinner, items off. */
  busy?: boolean;
}>();
const open = defineModel<boolean>("open", { default: false });
const emit = defineEmits<{ moveToBacklog: []; archive: [] }>();
</script>

<template>
  <DropdownMenu v-model:open="open">
    <DropdownMenuTrigger as-child>
      <Button
        variant="ghost"
        size="icon"
        class="size-6 text-muted-foreground opacity-0 transition-opacity group-hover:opacity-100 focus-visible:opacity-100 data-[state=open]:opacity-100 [@media(hover:none)]:opacity-100"
        :aria-label="`Actions for ${ticketKey}`"
        data-testid="card-actions"
      >
        <Loader2 v-if="busy" class="size-4 animate-spin" />
        <Ellipsis v-else class="size-4" />
      </Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" class="w-44">
      <DropdownMenuItem v-if="actions.includes('backlog')" :disabled="busy" data-testid="action-backlog" @select="emit('moveToBacklog')">
        <Inbox /> Move to backlog
      </DropdownMenuItem>
      <DropdownMenuItem v-if="actions.includes('archive')" :disabled="busy" data-testid="action-archive" @select="emit('archive')">
        <Archive /> Archive
      </DropdownMenuItem>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
