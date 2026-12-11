<script setup lang="ts">
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { LABEL_SWATCH_CLASSES, type Label } from "@/services/labels";

const props = defineProps<{
  /** On the ticket. */
  selected: Label[];
  /** The board's labels. */
  options: Label[];
  disabled?: boolean;
}>();
const emit = defineEmits<{ toggle: [labelId: string, add: boolean] }>();

const has = (id: string) => props.selected.some((l) => l.id === id);
</script>

<template>
  <DropdownMenu>
    <DropdownMenuTrigger as-child :disabled="disabled">
      <slot />
    </DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="w-60" data-testid="label-menu">
      <DropdownMenuLabel>Labels</DropdownMenuLabel>
      <DropdownMenuSeparator />
      <p v-if="!options.length" class="px-2 py-1.5 text-sm text-muted-foreground">
        This board has no labels yet. Board Admins add them in Board settings.
      </p>
      <DropdownMenuCheckboxItem
        v-for="label in options"
        :key="label.id"
        :model-value="has(label.id)"
        :data-testid="`label-option-${label.name}`"
        @select.prevent
        @update:model-value="(on: boolean) => emit('toggle', label.id, on)"
      >
        <span :class="['size-2.5 shrink-0 rounded-full', LABEL_SWATCH_CLASSES[label.color]]" aria-hidden="true" />
        <span class="truncate">{{ label.name }}</span>
      </DropdownMenuCheckboxItem>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
