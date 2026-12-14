<script setup lang="ts">
import { nextTick, ref } from "vue";
import { Plus } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { TICKET_MAX_TITLE, ticketService, type Ticket } from "@/services/tickets";

const props = defineProps<{
  boardId: string;
  columnId: string;
  columnName: string;
  /** The column has no tickets: the button is the column's dashed empty slot (the column still takes drops). */
  empty?: boolean;
}>();
const emit = defineEmits<{ created: [ticket: Ticket] }>();

const toast = useAppToast();
const adding = ref(false);
const title = ref("");
const input = ref<InstanceType<typeof Input> | null>(null);

async function open() {
  adding.value = true;
  await nextTick();
  (input.value?.$el as HTMLInputElement | undefined)?.focus();
}

function close() {
  adding.value = false;
  title.value = "";
}

/**
 * Enter creates and keeps the box open for the next one. Several Enters in a row each create a
 * ticket in order: the box clears at once, so typing goes on while the request runs.
 */
let queue: Promise<void> = Promise.resolve();
function submit(event?: KeyboardEvent) {
  if (event?.isComposing) return; // Enter that confirms an IME candidate, not the title
  event?.preventDefault();
  const text = title.value.trim();
  if (!text) return;
  title.value = "";
  queue = queue.then(async () => {
    try {
      emit("created", await ticketService.create(props.boardId, props.columnId, text));
    } catch (err) {
      toast.error(toApiError(err).message);
      // Give it back to try again (reopening the box if they clicked away meanwhile), unless they typed on.
      if (!title.value) {
        title.value = text;
        if (!adding.value) void open();
      }
    }
  });
}

function onBlur() {
  if (!title.value.trim()) close();
}
</script>

<template>
  <div>
    <!-- No top margin: the column's scroll box above ends in padding (room for a hovered card's shadow). -->
    <Input
      v-if="adding"
      ref="input"
      v-model="title"
      :maxlength="TICKET_MAX_TITLE"
      placeholder="Ticket title, then Enter"
      :aria-label="`New ticket in ${columnName}`"
      class="h-10 rounded-xl border-transparent bg-card shadow-card focus-visible:border-ring"
      data-testid="add-ticket-input"
      @keydown.enter="submit($event)"
      @keydown.esc.prevent="close"
      @blur="onBlur"
    />
    <!-- Quiet until wanted: plain muted text, a card-coloured backing under the pointer. In an empty column
         it is the dashed slot itself, so the column shows one empty state, not a slot and a button. -->
    <Button
      v-else
      variant="ghost"
      size="sm"
      :class="[
        'w-full justify-start text-muted-foreground hover:bg-card/70 hover:text-foreground hover:shadow-card dark:hover:bg-card/60',
        empty
          ? 'h-16 rounded-xl border-2 border-dashed border-foreground/10 px-3 hover:border-transparent dark:border-white/8'
          : 'rounded-lg px-2',
      ]"
      data-testid="add-ticket"
      @click="open"
    >
      <Plus class="size-4" /> Add ticket
    </Button>
  </div>
</template>
