<script setup lang="ts">
import { nextTick, ref } from "vue";
import { Plus } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { COLUMN_CATEGORY_LABELS, COLUMN_MAX_NAME, type Board, type ColumnCategory } from "@/services/boards";

/**
 * "+ Add column" after the board's last column (#91). Enter adds it at the end and keeps the box open
 * for the next one, like "+ Add" for tickets; Esc or leaving it empty closes it. The parent sends the
 * call and resolves to the new board, or undefined when it was refused (the toast says why).
 */
const props = defineProps<{ add: (name: string, category: ColumnCategory) => Promise<Board | undefined> }>();

const categories = Object.entries(COLUMN_CATEGORY_LABELS) as [Exclude<ColumnCategory, "Backlog">, string][];
const open = ref(false);
const name = ref("");
const category = ref<ColumnCategory>("Started");
const input = ref<InstanceType<typeof Input> | null>(null);
const form = ref<HTMLFormElement | null>(null);

async function start() {
  open.value = true;
  await nextTick();
  (input.value?.$el as HTMLInputElement | undefined)?.focus();
}
function close() {
  open.value = false;
  name.value = "";
}

async function submit() {
  const text = name.value.trim();
  if (!text) return;
  name.value = ""; // typing the next one can start at once
  const board = await props.add(text, category.value);
  if (!board && !name.value) name.value = text; // refused: give it back to fix
}

/** Clicking away closes an empty box; the category picker opens outside it, so that doesn't count. */
function onFocusOut(event: FocusEvent) {
  const to = event.relatedTarget as Node | null;
  if (to && form.value?.contains(to)) return;
  if (to && (to as HTMLElement).closest?.("[role=listbox]")) return;
  if (!name.value.trim()) close();
}
</script>

<template>
  <div class="w-72 shrink-0 max-sm:w-[calc(100vw-4rem)]" data-testid="add-column-slot">
    <form
      v-if="open"
      ref="form"
      class="flex flex-col gap-2 rounded-2xl bg-lane p-2"
      novalidate
      data-testid="board-add-column-form"
      @submit.prevent="submit"
      @focusout="onFocusOut"
      @keydown.esc.prevent="close"
    >
      <Input
        ref="input"
        v-model="name"
        :maxlength="COLUMN_MAX_NAME"
        placeholder="Column name, then Enter"
        aria-label="New column name"
        class="h-8 bg-card"
        data-testid="board-new-column-name"
      />
      <div class="flex items-center gap-2">
        <Select v-model="category">
          <SelectTrigger size="sm" class="flex-1 bg-card" aria-label="New column category" data-testid="board-new-column-category">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem v-for="[value, label] in categories" :key="value" :value="value">{{ label }}</SelectItem>
          </SelectContent>
        </Select>
        <Button type="submit" size="sm" data-testid="board-add-column-submit">Add</Button>
      </div>
    </form>
    <Button
      v-else
      variant="ghost"
      class="h-10 w-full justify-start rounded-2xl border-2 border-dashed border-foreground/[0.08] text-muted-foreground hover:border-foreground/15 hover:bg-lane hover:text-foreground dark:border-white/[0.07]"
      data-testid="board-add-column"
      @click="start"
    >
      <Plus class="size-4" /> Add column
    </Button>
  </div>
</template>
