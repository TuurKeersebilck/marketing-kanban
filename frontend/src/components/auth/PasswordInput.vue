<script setup lang="ts">
import { ref } from "vue";
import { Eye, EyeOff } from "@lucide/vue";
import { Input } from "@/components/ui/input";

// id, autocomplete, aria-invalid and data-testid belong on the input itself (labels, password
// managers and tests find it there), not on the wrapper.
defineOptions({ inheritAttrs: false });

const model = defineModel<string>({ default: "" });
const visible = ref(false);
</script>

<template>
  <div class="relative">
    <Input v-bind="$attrs" v-model="model" :type="visible ? 'text' : 'password'" class="pr-10" />
    <!-- type="button": Enter in the field still submits the form. -->
    <button
      type="button"
      class="absolute inset-y-0 right-0 flex w-10 items-center justify-center rounded-r-md text-muted-foreground outline-none hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/50"
      :aria-label="visible ? 'Hide password' : 'Show password'"
      :aria-pressed="visible"
      data-testid="password-toggle"
      @click="visible = !visible"
    >
      <EyeOff v-if="visible" class="size-4" aria-hidden="true" />
      <Eye v-else class="size-4" aria-hidden="true" />
    </button>
  </div>
</template>
