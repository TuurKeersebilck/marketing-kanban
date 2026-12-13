<script setup lang="ts">
import { computed } from "vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import type { Assignee } from "@/services/tickets";

const props = withDefaults(defineProps<{ assignees: Assignee[]; max?: number; /** What a screen reader hears before the names. */ srPrefix?: string }>(), {
  max: 3,
  srPrefix: "Assigned to",
});

const shown = computed(() => props.assignees.slice(0, props.assignees.length > props.max ? props.max - 1 : props.max));
const hidden = computed(() => props.assignees.length - shown.value.length);
const label = computed(() =>
  props.assignees.map((a) => (a.isDisabled ? `${a.displayName} (disabled)` : a.displayName)).join(", "),
);
</script>

<template>
  <span v-if="assignees.length" class="flex -space-x-1.5" :title="label" data-testid="assignee-avatars">
    <UserAvatar
      v-for="a in shown"
      :key="a.id"
      :name="a.displayName"
      :url="a.avatarUrl"
      :class="['border-2 border-card bg-card', a.isDisabled && 'opacity-50 line-through']"
      aria-hidden="true"
    />
    <span
      v-if="hidden > 0"
      class="flex size-6 items-center justify-center rounded-full border-2 border-card bg-muted text-[10px] font-semibold"
      aria-hidden="true"
    >+{{ hidden }}</span>
    <span class="sr-only">{{ srPrefix }} {{ label }}</span>
  </span>
</template>
