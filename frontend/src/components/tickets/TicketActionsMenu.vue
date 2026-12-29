<script lang="ts">
/** What a card or backlog row offers in its quick menu (#145). */
export type TicketAction = "backlog" | "duplicate" | "archive";

/** A release still awaited by `openOnContextMenu`: calling it stops waiting. */
let awaiting: (() => void) | null = null;

/**
 * Right-click on a card or row: opens its ⋯ menu instead of the browser's. Only for a mouse: a long
 * press with a finger or pen starts a drag. A `contextmenu` that doesn't say (Firefox on Android,
 * older Safari) counts as a mouse only on a device with a fine pointer.
 *
 * Where the browser fires `contextmenu` with the button still down (macOS, Linux; also Ctrl+click),
 * the menu opens on the release: opened at once, that release would land on a menu item and pick it
 * (Reka selects on pointerup). Waiting stops without opening when the press is cancelled or the window
 * loses focus, and a new right-click replaces it, so no stray listener opens a menu later.
 */
export function openOnContextMenu(event: MouseEvent, open: () => void) {
  const kind = (event as PointerEvent).pointerType;
  const mouse = kind ? kind === "mouse" : !window.matchMedia?.("(pointer: coarse)").matches;
  if (!mouse) return;
  event.preventDefault();
  awaiting?.();
  if (!event.buttons) return open();

  const stop = () => {
    window.removeEventListener("pointerup", release, true);
    window.removeEventListener("pointercancel", stop, true);
    window.removeEventListener("blur", stop);
    awaiting = null;
  };
  const release = () => {
    stop();
    open();
  };
  window.addEventListener("pointerup", release, true);
  window.addEventListener("pointercancel", stop, true);
  window.addEventListener("blur", stop);
  awaiting = stop;
}
</script>

<script setup lang="ts">
import { Archive, CopyPlus, Ellipsis, Inbox, Loader2 } from "@lucide/vue";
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
const emit = defineEmits<{ moveToBacklog: []; duplicate: []; archive: [] }>();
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
      <DropdownMenuItem v-if="actions.includes('duplicate')" :disabled="busy" data-testid="action-duplicate" @select="emit('duplicate')">
        <CopyPlus /> Duplicate
      </DropdownMenuItem>
      <DropdownMenuItem v-if="actions.includes('archive')" :disabled="busy" data-testid="action-archive" @select="emit('archive')">
        <Archive /> Archive
      </DropdownMenuItem>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
