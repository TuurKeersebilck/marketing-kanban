<script setup lang="ts">
import { computed } from "vue";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuLabel,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import UserAvatar from "@/components/common/UserAvatar.vue";
import type { Assignee, UserRef } from "@/services/tickets";

/** Who asked for the work (#194): exactly one person, so choosing someone replaces the other and closes the list. */
const props = defineProps<{
  reporter: Assignee;
  /** Who can be picked: the same people who can be assigned. */
  options: UserRef[];
  disabled?: boolean;
}>();
const emit = defineEmits<{ select: [userId: string] }>();

/** A reporter who left the board or was disabled stays listed, as the current one. */
const items = computed(() => {
  const known = props.options.some((o) => o.id === props.reporter.id);
  const options = props.options.map((o) => ({ ...o, isDisabled: false }));
  return known ? options : [...options, props.reporter];
});
function choose(id: unknown) {
  if (id !== props.reporter.id) emit("select", String(id));
}
</script>

<template>
  <DropdownMenu>
    <DropdownMenuTrigger as-child :disabled="disabled">
      <slot />
    </DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="w-60" data-testid="reporter-menu">
      <DropdownMenuLabel>Reporter</DropdownMenuLabel>
      <DropdownMenuSeparator />
      <DropdownMenuRadioGroup :model-value="reporter.id" @update:model-value="choose">
        <DropdownMenuRadioItem v-for="user in items" :key="user.id" :value="user.id" :data-testid="`reporter-option-${user.id}`">
          <UserAvatar :name="user.displayName" :url="user.avatarUrl" :class="['size-5 text-[9px]', user.isDisabled && 'opacity-50']" aria-hidden="true" />
          <span class="truncate">{{ user.displayName }}</span>
          <span v-if="user.isDisabled" class="ml-auto text-xs text-muted-foreground">disabled</span>
        </DropdownMenuRadioItem>
      </DropdownMenuRadioGroup>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
