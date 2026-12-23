<script setup lang="ts">
import { ref, watch } from "vue";
import { Input } from "@/components/ui/input";
import { FIELD_MAX_DAY, FIELD_MIN_DAY, isPlausibleDay } from "@/lib/ticketFields";
import { dateValueClass, inputValueClass } from "@/lib/propertyClasses";
import { cn } from "cn";

/**
 * A day in the ticket panel (the due date, a date field). The browser reports every key: retyping 03/20 as 01/15 passes
 * through nothing at all ("0"), then 1 January, and the year through 0002. So what is half typed never counts, the field
 * isn't touched while someone types in it, and typed days are handed over with `now` false: the panel waits for a pause.
 * Attributes go to the input. It has no box of its own: the error takes a line below in the parent's wrapping row.
 */
defineOptions({ inheritAttrs: false });
const props = defineProps<{ value: string | null; id: string; class?: string }>();
const emit = defineEmits<{
  save: [value: string | null, now: boolean];
  /** Done typing: don't wait any longer. */
  leave: [];
}>();

const typed = ref("");
const error = ref<string | null>(null);
let input: HTMLInputElement | undefined;
let editing = false;
let byKey = false;
/** What counts while the field holds only part of a day: the one from before the typing, or from the last pause in it. */
let before: string | null = null;
let wholeSince = 0;
/** As long as the panel waits before it saves. */
const PAUSE = 1000;

const isWhole = (el: HTMLInputElement) => (el.value ? isPlausibleDay(el.value) : !el.validity.badInput);

watch(() => props.value, (value) => {
  if (editing) return;
  error.value = null;
  typed.value = value ?? "";
  if (input) input.value = typed.value; // also when only a part was typed: that reads as "" too
}, { immediate: true });

function start(event: Event) {
  input = event.target as HTMLInputElement;
  if (!editing) before = props.value;
  editing = true;
  return input;
}

function onKey(event: Event) {
  byKey = true;
  start(event); // a first part in an empty field changes nothing the browser reports
}

function onChange(event: Event) {
  const el = start(event);
  typed.value = el.value;
  if (Date.now() - wholeSince >= PAUSE) before = props.value; // saved by now
  if (isWhole(el)) {
    error.value = null;
    wholeSince = Date.now();
  }
  const value = isWhole(el) ? el.value || null : before;
  if (value !== props.value) emit("save", value, !byKey);
}

function onBlur() {
  if (!editing || !input) return;
  editing = false;
  if (!isWhole(input)) {
    error.value = "Enter a whole date, between 1900 and 2200."; // what was typed stays, to correct it
  } else {
    // Emptied key by key: the browser only reported the first part going, which read as half typed.
    const cleared = !input.value && before !== null && props.value !== null;
    if (cleared) emit("save", null, true);
    typed.value = cleared ? "" : (props.value ?? "");
  }
  emit("leave");
}
</script>

<template>
  <div class="contents">
    <Input
      v-bind="$attrs"
      :id="id"
      type="date"
      :min="FIELD_MIN_DAY"
      :max="FIELD_MAX_DAY"
      :class="cn(inputValueClass, dateValueClass, !typed && 'text-muted-foreground', props.class)"
      :model-value="typed"
      :aria-invalid="!!error"
      :aria-describedby="error ? `${id}-error` : undefined"
      @keydown="onKey"
      @pointerdown="byKey = false"
      @change="onChange"
      @blur="onBlur"
    />
    <p v-if="error" :id="`${id}-error`" role="alert" class="order-last basis-full px-2 text-xs text-destructive">{{ error }}</p>
  </div>
</template>
