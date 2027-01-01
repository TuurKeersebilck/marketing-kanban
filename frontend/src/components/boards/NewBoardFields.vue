<script setup lang="ts">
import { computed, ref, useId, watch } from "vue";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import type { ApiError } from "@/lib/apiError";
import { isValidPrefix, suggestPrefix } from "@/services/boards";

/** A new board's name and prefix, with what is wrong with them: for creating one and for importing one (#255). */
const props = defineProps<{ touched: boolean; error: ApiError | null }>();
const name = defineModel<string>("name", { required: true });
const prefix = defineModel<string>("prefix", { required: true });

/** The prefix follows the name until the user types one themselves. */
const prefixEdited = ref(!!prefix.value);
watch(name, (value) => {
  if (!prefixEdited.value) prefix.value = suggestPrefix(value);
}, { immediate: true });

function onPrefixInput(value: string | number) {
  prefixEdited.value = true;
  // Letters A to Z only, removed before uppercasing: "ı".toUpperCase() would turn into "I".
  prefix.value = String(value).replace(/[^A-Za-z]/g, "").toUpperCase().slice(0, 6);
}

const nameError = computed(() => {
  if (props.touched && !name.value.trim()) return "Enter a name.";
  return props.error?.fieldErrors.name?.[0] ?? null;
});
const prefixError = computed(() => {
  if (props.touched && !isValidPrefix(prefix.value)) return "Use 2 to 6 letters, A to Z.";
  if (props.error?.code === "PREFIX_TAKEN") return props.error.message;
  return props.error?.fieldErrors.prefix?.[0] ?? null;
});

// Not fixed ids: the page to import a board can have the Create board dialog over it, with the same fields.
const nameId = useId();
const prefixId = useId();
defineExpose({
  focusName: () => document.getElementById(nameId)?.focus(),
  focusPrefix: () => document.getElementById(prefixId)?.focus(),
});
</script>

<template>
    <div class="flex flex-col gap-1.5">
      <Label :for="nameId">Name</Label>
      <Input
        :id="nameId"
        v-model="name"
        maxlength="100"
        placeholder="Social media"
        :aria-invalid="!!nameError"
        data-testid="board-name"
      />
      <p v-if="nameError" class="text-xs text-destructive">{{ nameError }}</p>
    </div>
    <div class="flex flex-col gap-1.5">
      <Label :for="prefixId">Prefix</Label>
      <Input
        :id="prefixId"
        :model-value="prefix"
        maxlength="6"
        class="w-32 font-mono tracking-wider uppercase"
        placeholder="SOC"
        :aria-invalid="!!prefixError"
        data-testid="board-prefix"
        @update:model-value="onPrefixInput"
      />
      <p v-if="prefixError" class="text-xs text-destructive" data-testid="prefix-error">{{ prefixError }}</p>
      <p v-else class="text-xs text-muted-foreground">2 to 6 letters. It can't change once the board has tickets.</p>
    </div>
</template>
