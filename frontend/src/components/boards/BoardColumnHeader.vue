<script setup lang="ts">
import { nextTick, ref } from "vue";
import { ArrowLeft, ArrowRight, Ellipsis, Pencil, Tag, Trash2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuSub,
  DropdownMenuSubContent,
  DropdownMenuSubTrigger,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { COLUMN_CATEGORY_LABELS, COLUMN_MAX_NAME, type Column, type ColumnCategory } from "@/services/boards";

/**
 * A column's header on the board (#91): name and ticket count, and for people who manage columns a
 * menu with the same actions as Board settings → Columns. The parent sends the calls.
 */
const props = defineProps<{
  column: Column;
  count: number;
  canManage: boolean;
  isFirst: boolean;
  isLast: boolean;
}>();
const emit = defineEmits<{
  rename: [name: string];
  recategorise: [category: ColumnCategory];
  move: [direction: -1 | 1];
  delete: [];
}>();

const categories = Object.entries(COLUMN_CATEGORY_LABELS) as [Exclude<ColumnCategory, "Backlog">, string][];

const renaming = ref(false);
const draft = ref("");
const input = ref<InstanceType<typeof Input> | null>(null);
/** "Rename" in the menu: the menu gives focus back to its button when it closes, so focus the field after that. */
let renameNext = false;
function startRename() {
  renameNext = true;
}
async function onMenuClosed(event: Event) {
  if (!renameNext) return;
  renameNext = false;
  event.preventDefault();
  draft.value = props.column.name;
  renaming.value = true;
  await nextTick();
  const el = input.value?.$el as HTMLInputElement | undefined;
  el?.focus();
  el?.select();
}
/**
 * Enter or leaving the field saves, like the other fields that save themselves. Enter on an empty
 * name keeps the field open and says why; leaving it empty puts the saved name back (as in Board
 * settings). Esc keeps the old name.
 */
const emptyError = ref(false);
function finishRename(event?: KeyboardEvent) {
  if (!renaming.value) return;
  const name = draft.value.trim();
  if (!name && event) {
    emptyError.value = true;
    return;
  }
  cancelRename();
  if (name && name !== props.column.name) emit("rename", name);
}
function cancelRename() {
  renaming.value = false;
  emptyError.value = false;
}

function onCategory(value: unknown) {
  if (value !== props.column.category) emit("recategorise", value as ColumnCategory);
}

const confirmOpen = ref(false);
</script>

<template>
  <div class="group/header flex min-h-8 items-center gap-2 text-sm">
    <!-- The ⋯ menu shows on hover over the column (or this header), on focus and always on touch screens. -->
    <StatusGlyph :category="column.category" />
    <div v-if="renaming" class="flex min-w-0 flex-1 flex-col gap-1">
      <Input
      ref="input"
      v-model="draft"
      :maxlength="COLUMN_MAX_NAME"
      class="h-7 bg-card"
      :aria-label="`Name of ${column.name}`"
      :aria-invalid="emptyError"
      data-testid="column-rename-input"
      @input="emptyError = false"
      @keydown.enter.prevent="finishRename"
      @keydown.esc.prevent="cancelRename"
      @blur="finishRename()"
    />
    <p v-if="emptyError" class="text-xs font-normal text-destructive" data-testid="column-rename-error">Enter a name.</p>
    </div>
    <template v-else>
      <h3 class="min-w-0 truncate font-semibold tracking-[-0.005em]" data-testid="column-title">{{ column.name }}</h3>
      <span class="count-pill">{{ count }}</span>
    </template>
    <span class="ml-auto flex shrink-0 items-center">
      <DropdownMenu v-if="canManage">
        <DropdownMenuTrigger as-child>
          <Button
            variant="ghost"
            size="icon"
            class="size-7 text-muted-foreground transition-opacity hover:bg-foreground/6 opacity-0 group-hover/header:opacity-100 group-hover/lane:opacity-100 focus-visible:opacity-100 data-[state=open]:bg-foreground/6 data-[state=open]:opacity-100 [@media(hover:none)]:opacity-100"
            :aria-label="`Column actions for ${column.name}`"
            data-testid="column-menu"
          >
            <Ellipsis class="size-4" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end" class="w-48" @close-auto-focus="onMenuClosed">
          <DropdownMenuItem data-testid="column-menu-rename" @select="startRename"><Pencil /> Rename</DropdownMenuItem>
          <DropdownMenuSub>
            <DropdownMenuSubTrigger data-testid="column-menu-category"><Tag class="size-4 text-muted-foreground" /> Category</DropdownMenuSubTrigger>
            <DropdownMenuSubContent>
              <DropdownMenuRadioGroup :model-value="column.category" @update:model-value="onCategory">
                <DropdownMenuRadioItem
                  v-for="[value, label] in categories"
                  :key="value"
                  :value="value"
                  :data-testid="`column-category-${value}`"
                >
                  {{ label }}
                </DropdownMenuRadioItem>
              </DropdownMenuRadioGroup>
            </DropdownMenuSubContent>
          </DropdownMenuSub>
          <DropdownMenuItem :disabled="isFirst" data-testid="column-menu-left" @select="emit('move', -1)"><ArrowLeft /> Move left</DropdownMenuItem>
          <DropdownMenuItem :disabled="isLast" data-testid="column-menu-right" @select="emit('move', 1)"><ArrowRight /> Move right</DropdownMenuItem>
          <DropdownMenuSeparator />
          <DropdownMenuItem variant="destructive" data-testid="column-menu-delete" @select="confirmOpen = true"><Trash2 /> Delete</DropdownMenuItem>
        </DropdownMenuContent>
      </DropdownMenu>
    </span>

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ column.name }}?</AlertDialogTitle>
          <AlertDialogDescription>
            Only empty columns can be deleted, archived tickets included. A board always keeps its Backlog column and at least one Done column.
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction
            class="bg-destructive text-white hover:bg-destructive/90"
            data-testid="confirm-delete-column"
            @click="emit('delete')"
          >
            Delete
          </AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </div>
</template>
