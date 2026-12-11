<script setup lang="ts">
import { nextTick, ref } from "vue";
import { Plus } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import { TICKET_MAX_TITLE, ticketService, type Ticket } from "@/services/tickets";

const props = defineProps<{ boardId: string; columnId: string; columnName: string }>();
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
  <div class="mt-1">
    <Input
      v-if="adding"
      ref="input"
      v-model="title"
      :maxlength="TICKET_MAX_TITLE"
      placeholder="Ticket title, then Enter"
      :aria-label="`New ticket in ${columnName}`"
      class="bg-background"
      data-testid="add-ticket-input"
      @keydown.enter="submit($event)"
      @keydown.esc.prevent="close"
      @blur="onBlur"
    />
    <Button
      v-else
      variant="ghost"
      size="sm"
      class="w-full justify-start text-muted-foreground"
      data-testid="add-ticket"
      @click="open"
    >
      <Plus class="size-4" /> Add
    </Button>
  </div>
</template>
