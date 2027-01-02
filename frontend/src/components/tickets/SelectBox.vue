<script setup lang="ts">
import { Checkbox } from "@/components/ui/checkbox";

/** The box that ticks a ticket or a whole column (#257). With Shift: everything from the last one up to here. */
defineProps<{ checked: boolean | "indeterminate"; label: string }>();
const emit = defineEmits<{ toggle: [range: boolean] }>();
</script>

<template>
  <!-- Bigger to hit than it looks. Shift and a press would also select the text in between. -->
  <Checkbox
    :model-value="checked"
    class="relative bg-card after:absolute after:-inset-x-2.5 after:-inset-y-3"
    :aria-label="label"
    @mousedown.shift.prevent
    @click="(event: MouseEvent) => emit('toggle', event.shiftKey)"
  />
</template>
