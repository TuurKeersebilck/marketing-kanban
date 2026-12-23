<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { oneLine, useGrowingText } from "@/composables/useGrowingText";
import { formatDay } from "@/lib/activity";
import { dateValueClass, inputValueClass, selectValueClass } from "@/lib/propertyClasses";
import { FIELD_MAX_DAY, FIELD_MIN_DAY, formatNumber, parseNumber } from "@/lib/ticketFields";
import { CUSTOM_FIELD_MAX_TEXT, type BoardField } from "@/services/boards";

/**
 * The value of one of the board's own fields (#197) in the ticket panel. Text and numbers save on leaving the field or
 * Enter, like the title; the rest right away. `value` is as the server stores it (backend CustomField.TryRead).
 */
const props = defineProps<{
  field: BoardField;
  value: string | null;
  editable: boolean;
  /** The label points at it. */
  id: string;
}>();
const emit = defineEmits<{ save: [value: string | null] }>();

const option = computed(() => props.field.options?.find((o) => o.id === props.value));
/** As people read it; null when there is nothing. */
const shown = computed(() => {
  if (props.field.type === "Checkbox") return props.value === "true" ? "Yes" : "No";
  if (props.field.type === "Dropdown") return option.value?.name ?? null;
  if (props.value === null) return null;
  if (props.field.type === "Number") return formatNumber(props.value);
  return props.field.type === "Date" ? formatDay(props.value) : props.value;
});

const typed = ref("");
const error = ref<string | null>(null);
const editing = ref(false);
/** What was there when the typing began; null when that was already wrong. */
let before: string | null = "";
const resting = (value: string | null) => (value !== null && props.field.type === "Number" ? formatNumber(value) : (value ?? ""));
// Someone else's change shows at once, but never under the hands of who is typing.
watch(() => props.value, (value) => {
  if (!editing.value && !error.value) typed.value = resting(value);
}, { immediate: true });

function start() {
  editing.value = true;
  before = error.value ? null : typed.value;
}
function commit() {
  editing.value = false;
  const text = oneLine(typed.value).trim();
  let value = props.value;
  if (text !== before) {
    value = props.field.type === "Number" && text ? parseNumber(text) : text || null;
    if (text && value === null) {
      error.value = "Enter a number with at most 2 decimals, below a trillion.";
      return; // what was typed stays, to correct it
    }
  }
  error.value = null;
  typed.value = resting(value);
  if (value !== props.value) emit("save", value);
}
function onEnter(event: KeyboardEvent) {
  if (event.isComposing) return; // confirming an IME candidate
  event.preventDefault();
  (event.target as HTMLElement).blur();
}

const textField = ref<HTMLTextAreaElement | null>(null);
useGrowingText(textField, () => typed.value);

const fits = (day: string) => day >= FIELD_MIN_DAY && day <= FIELD_MAX_DAY;
/** While someone types the year 2026 the field passes through 0002, 0020 and 0202: those aren't sent. */
function onDate(day: string) {
  typed.value = day;
  if (day && !fits(day)) return;
  error.value = null;
  if ((day || null) !== props.value) emit("save", day || null);
}
function clearDate() {
  error.value = null;
  typed.value = "";
  emit("save", null);
}
function leaveDate() {
  editing.value = false;
  if (typed.value && !fits(typed.value)) {
    error.value = "Enter a date between 1900 and 2200.";
    return;
  }
  error.value = null;
  typed.value = props.value ?? "";
}
</script>

<template>
  <div class="flex min-h-9 min-w-0 flex-col justify-center" :data-custom-field="field.key" :data-testid="`custom-${field.name}`">
    <span v-if="!editable" class="py-1 wrap-anywhere" :class="shown === null && 'text-muted-foreground'">{{ shown ?? "None" }}</span>

    <textarea
      v-else-if="field.type === 'Text'"
      :id="id"
      ref="textField"
      v-model="typed"
      rows="1"
      :maxlength="CUSTOM_FIELD_MAX_TEXT"
      placeholder="Empty"
      class="-ml-2 block min-h-8 w-[calc(100%+0.5rem)] resize-none overflow-hidden rounded-md border border-transparent bg-transparent px-2 py-1.5 text-sm leading-5 outline-none wrap-anywhere placeholder:text-muted-foreground hover:bg-accent focus-visible:border-ring focus-visible:bg-card focus-visible:ring-[3px] focus-visible:ring-ring/50 max-sm:text-base dark:hover:bg-accent/60"
      @focus="start"
      @blur="commit"
      @keydown.enter="onEnter"
    />
    <Input
      v-else-if="field.type === 'Number'"
      :id="id"
      v-model="typed"
      inputmode="decimal"
      autocomplete="off"
      maxlength="30"
      placeholder="Empty"
      :class="[inputValueClass, 'w-48 max-w-full tabular-nums']"
      :aria-invalid="!!error"
      :aria-describedby="error ? `${id}-error` : undefined"
      @focus="start"
      @blur="commit"
      @keydown.enter="onEnter"
    />
    <div v-else-if="field.type === 'Date'" class="flex flex-wrap items-center gap-1">
      <Input
        :id="id"
        type="date"
        :min="FIELD_MIN_DAY"
        :max="FIELD_MAX_DAY"
        :class="[inputValueClass, dateValueClass, !typed && 'text-muted-foreground']"
        :model-value="typed"
        :aria-invalid="!!error"
        :aria-describedby="error ? `${id}-error` : undefined"
        @focus="editing = true"
        @change="onDate(($event.target as HTMLInputElement).value)"
        @blur="leaveDate"
      />
      <Button v-if="value" variant="ghost" size="sm" class="ml-auto text-muted-foreground hover:text-foreground" :aria-label="`Clear ${field.name}`" @click="clearDate">
        Clear
      </Button>
    </div>
    <Select
      v-else-if="field.type === 'Dropdown'"
      :model-value="option?.id ?? 'none'"
      @update:model-value="(picked) => emit('save', picked === 'none' ? null : String(picked))"
    >
      <SelectTrigger :id="id" size="sm" :class="selectValueClass">
        <SelectValue>
          <span class="truncate" :class="!option && 'text-muted-foreground'">{{ option?.name ?? "Empty" }}</span>
        </SelectValue>
      </SelectTrigger>
      <SelectContent>
        <SelectItem value="none">None</SelectItem>
        <SelectItem v-for="o in field.options" :key="o.id" :value="o.id">{{ o.name }}</SelectItem>
      </SelectContent>
    </Select>
    <!-- The label beside it ticks it too; the area around the box makes it easy to hit on a phone. -->
    <Checkbox
      v-else-if="field.type === 'Checkbox'"
      :id="id"
      class="relative after:absolute after:-inset-2.5"
      :model-value="value === 'true'"
      @update:model-value="(on) => emit('save', on === true ? 'true' : null)"
    />

    <p v-if="error" :id="`${id}-error`" role="alert" class="pb-1 text-xs text-destructive">{{ error }}</p>
  </div>
</template>
