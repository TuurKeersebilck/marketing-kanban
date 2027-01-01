<script setup lang="ts">
import { computed } from "vue";
import {
  DropdownMenu,
  DropdownMenuCheckboxItem,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import UserAvatar from "@/components/common/UserAvatar.vue";
import type { Assignee, UserRef } from "@/services/tickets";

const props = withDefaults(defineProps<{
  assignees: Assignee[];
  /** Who can be assigned (enabled members and Workspace Admins). */
  options: UserRef[];
  disabled?: boolean;
  /** The same picker serves watchers: its heading and test ids. */
  label?: string;
  testid?: string;
  emptyText?: string;
  /** Only shows who is on the list. */
  readonly?: boolean;
  /** For several tickets (#257): who is on some of them (`assignees`: on all of them). Each choice closes the menu. */
  partly?: Assignee[];
}>(), { label: "Assignees", testid: "assignee", emptyText: "Nobody to assign" });
const emit = defineEmits<{ toggle: [userId: string, assign: boolean] }>();

/** Current assignees who can't be picked any more (disabled, left the board) stay listed so they can be removed. */
const items = computed(() => {
  if (props.readonly) return props.assignees;
  const extra = [...props.assignees, ...(props.partly ?? [])].filter((a) => !props.options.some((o) => o.id === a.id));
  return [...props.options.map((o) => ({ ...o, isDisabled: false })), ...extra];
});
const assigned = (id: string) => props.assignees.some((a) => a.id === id) || (props.partly?.some((a) => a.id === id) ? "indeterminate" : false);
</script>

<template>
  <DropdownMenu>
    <DropdownMenuTrigger as-child :disabled="disabled">
      <slot />
    </DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="w-60" :data-testid="`${testid}-menu`">
      <DropdownMenuLabel>{{ label }}</DropdownMenuLabel>
      <DropdownMenuSeparator />
      <p v-if="!items.length" class="px-2 py-1.5 text-sm text-muted-foreground">{{ emptyText }}</p>
      <component
        :is="readonly ? DropdownMenuItem : DropdownMenuCheckboxItem"
        v-for="user in items"
        :key="user.id"
        v-bind="readonly ? {} : { modelValue: assigned(user.id), 'onUpdate:modelValue': (on: boolean) => emit('toggle', user.id, on) }"
        :data-testid="`${testid}-option-${user.id}`"
        @select="(event: Event) => !partly && event.preventDefault()"
      >
        <UserAvatar :name="user.displayName" :url="user.avatarUrl" :class="['size-5 text-[9px]', user.isDisabled && 'opacity-50']" aria-hidden="true" />
        <span class="truncate">{{ user.displayName }}</span>
        <span v-if="user.isDisabled" class="ml-auto text-xs text-muted-foreground">disabled</span>
      </component>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
