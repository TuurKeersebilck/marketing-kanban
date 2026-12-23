<script setup lang="ts">
import { computed, nextTick, ref, watch } from "vue";
import { Loader2, Plus, Trash2, X } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { CUSTOM_FIELD_TYPES } from "@/lib/ticketFields";
import {
  CUSTOM_FIELD_MAX_NAME,
  CUSTOM_FIELD_MAX_OPTIONS,
  customFieldService,
  type Board,
  type BoardField,
  type CustomFieldType,
  type FieldUsage,
  isStaleFieldError as isStale,
} from "@/services/boards";

/** Add one of the board's own fields, or change one (#197): its name, and a dropdown's options. */
const props = defineProps<{
  boardId: string;
  /** The field to change; null adds one. */
  field: BoardField | null;
}>();
const open = defineModel<boolean>("open", { required: true });
const emit = defineEmits<{
  saved: [board: Board];
  remove: [field: BoardField];
  /** Someone else changed or deleted it meanwhile: the board on screen is out of date. */
  stale: [];
}>();
const toast = useAppToast();

const name = ref("");
const type = ref<CustomFieldType>("Text");
/** `id`: an option that exists already. `row` keeps an input the same one while others come and go. */
const options = ref<{ row: number; id?: string; name: string }[]>([]);
const removed = ref<{ id: string; name: string }[]>([]);
const usage = ref<FieldUsage | null>(null);
const touched = ref(false);
let rows = 0;

const { execute, loading, error } = useApiCall((send: () => Promise<Board>) => send());

watch(open, (isOpen) => {
  if (!isOpen) return;
  name.value = props.field?.name ?? "";
  type.value = props.field?.type ?? "Text";
  options.value = (props.field?.options ?? []).map((o) => ({ row: rows++, ...o }));
  removed.value = [];
  usage.value = null;
  touched.value = false;
  error.value = null;
  if (props.field?.type === "Dropdown") void loadUsage(props.field.key);
}, { immediate: true });

/** Only for the warning under a removed option; without it that says the same, less exactly. */
async function loadUsage(fieldId: string) {
  try {
    const loaded = await customFieldService.usage(props.boardId, fieldId);
    if (props.field?.key === fieldId) usage.value = loaded;
  } catch {
    usage.value = null;
  }
}

function onType(picked: unknown) {
  type.value = picked as CustomFieldType;
  if (type.value === "Dropdown" && !options.value.length) options.value.push({ row: rows++, name: "" });
}

const list = ref<HTMLElement | null>(null);
const inputs = () => [...(list.value?.querySelectorAll<HTMLInputElement>("input") ?? [])];
async function addOption(after = options.value.length - 1) {
  if (options.value.length >= CUSTOM_FIELD_MAX_OPTIONS) return;
  options.value.splice(after + 1, 0, { row: rows++, name: "" });
  await nextTick();
  inputs()[after + 1]?.focus();
}
async function removeOption(index: number) {
  const [gone] = options.value.splice(index, 1);
  if (gone?.id) removed.value.push({ id: gone.id, name: props.field?.options?.find((o) => o.id === gone.id)?.name ?? gone.name });
  await nextTick(); // the button that had the focus is gone
  const left = inputs();
  (left[Math.min(index, left.length - 1)] ?? list.value?.querySelector("button"))?.focus();
}

/** What removing options does to tickets. */
const removalNote = computed(() => {
  if (!removed.value.length) return null;
  if (!usage.value) return "Tickets with a removed option have this field empty after saving.";
  const lost = removed.value
    .map((o) => ({ name: o.name, tickets: usage.value!.options.find((u) => u.id === o.id)?.tickets ?? 0 }))
    .filter((o) => o.tickets);
  if (!lost.length) return null;
  return `Saving empties this field on ${lost.map((o) => `${o.tickets} ${o.tickets === 1 ? "ticket" : "tickets"} with ${o.name}`).join(" and ")}.`;
});

/** An empty row somebody added and didn't use is left out. */
const filled = computed(() => options.value.map((o) => ({ ...o, name: o.name.trim() })).filter((o) => o.id || o.name));
const nameError = computed(() => {
  if (touched.value && !name.value.trim()) return "Enter a name.";
  if (error.value?.code === "FIELD_NAME_TAKEN") return error.value.message;
  return error.value?.fieldErrors.name?.[0] ?? null;
});
const optionsError = computed(() => {
  if (type.value !== "Dropdown") return null;
  if (touched.value) {
    if (!filled.value.length) return "Add at least one option.";
    if (filled.value.some((o) => !o.name)) return "Give every option a name, or remove it.";
    if (new Set(filled.value.map((o) => o.name.toUpperCase())).size < filled.value.length) return "Two options have the same name.";
  }
  return error.value?.fieldErrors.options?.[0] ?? null;
});
const formError = computed(() =>
  error.value && error.value.code !== "FIELD_NAME_TAKEN" && !Object.keys(error.value.fieldErrors).length ? error.value.message : null,
);

async function submit() {
  if (loading.value) return;
  touched.value = true;
  error.value = null;
  if (nameError.value || optionsError.value) return;
  const { boardId, field } = props;
  const title = name.value.trim();
  const choices = type.value === "Dropdown" ? filled.value : [];
  // Only what changed: an option someone else renamed meanwhile keeps their name.
  const changed = choices.filter((o) => o.name !== field?.options?.find((old) => old.id === o.id)?.name).map((o) => ({ id: o.id, name: o.name }));
  if (field && title === field.name && !changed.length && !removed.value.length) {
    open.value = false;
    return;
  }
  const board = await execute(() =>
    field
      ? customFieldService.change(boardId, field.key, title, changed, removed.value.map((o) => o.id))
      : customFieldService.add(boardId, title, type.value, choices.map((o) => o.name)));
  if (!board) {
    if (isStale(error.value)) emit("stale");
    return;
  }
  emit("saved", board);
  open.value = false;
  toast.success(field ? `Field ${title} saved` : `Field ${title} added`);
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogContent class="sm:max-w-md" data-testid="field-dialog">
      <DialogHeader>
        <DialogTitle>{{ field ? "Edit field" : "Add field" }}</DialogTitle>
        <DialogDescription>
          {{ field ? "Tickets show the new names at once, and keep what is filled in." : "Every ticket on this board gets it, empty at first." }}
        </DialogDescription>
      </DialogHeader>

      <form class="flex flex-col gap-5" novalidate @submit.prevent="submit">
        <p v-if="formError" role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive">
          {{ formError }}
        </p>
        <div class="flex flex-col gap-1.5">
          <Label for="field-name">Name</Label>
          <Input
            id="field-name"
            v-model="name"
            :maxlength="CUSTOM_FIELD_MAX_NAME"
            placeholder="Budget"
            autocomplete="off"
            :aria-invalid="!!nameError"
            :aria-describedby="nameError ? 'field-name-error' : undefined"
            data-testid="field-name"
          />
          <p v-if="nameError" id="field-name-error" class="text-xs text-destructive">{{ nameError }}</p>
        </div>

        <div class="flex flex-col gap-1.5">
          <Label for="field-type">Type</Label>
          <Select :model-value="type" :disabled="!!field" @update:model-value="onType">
            <SelectTrigger id="field-type" class="w-full" aria-describedby="field-type-hint" data-testid="field-type">
              <SelectValue>
                <component :is="CUSTOM_FIELD_TYPES[type].icon" class="size-4 text-muted-foreground" aria-hidden="true" />{{ CUSTOM_FIELD_TYPES[type].label }}
              </SelectValue>
            </SelectTrigger>
            <SelectContent>
              <SelectItem v-for="(t, key) in CUSTOM_FIELD_TYPES" :key="key" :value="key">
                <component :is="t.icon" class="size-4 text-muted-foreground" aria-hidden="true" />{{ t.label }}
              </SelectItem>
            </SelectContent>
          </Select>
          <p id="field-type-hint" class="text-xs text-muted-foreground">
            {{ field ? "The type can't change after adding the field." : `${CUSTOM_FIELD_TYPES[type].hint} The type can't change later.` }}
          </p>
        </div>

        <fieldset v-if="type === 'Dropdown'" class="flex min-w-0 flex-col gap-1.5">
          <legend class="mb-1.5 text-sm leading-none font-medium">Options</legend>
          <div ref="list" class="flex flex-col gap-1.5">
            <div v-for="(option, index) in options" :key="option.row" class="flex items-center gap-1">
              <Input
                v-model="option.name"
                :maxlength="CUSTOM_FIELD_MAX_NAME"
                autocomplete="off"
                :aria-label="`Option ${index + 1}`"
                :aria-invalid="touched && !!option.id && !option.name.trim()"
                data-testid="field-option"
                @keydown.enter="(e: KeyboardEvent) => { if (!e.isComposing) { e.preventDefault(); addOption(index); } }"
              />
              <Button
                type="button"
                variant="ghost"
                size="icon"
                class="shrink-0 text-muted-foreground hover:text-foreground"
                :aria-label="`Remove ${option.name || `option ${index + 1}`}`"
                data-testid="field-option-remove"
                @click="removeOption(index)"
              >
                <X class="size-4" />
              </Button>
            </div>
            <Button
              type="button"
              variant="ghost"
              size="sm"
              class="-ml-2 self-start text-muted-foreground hover:text-foreground"
              :disabled="options.length >= CUSTOM_FIELD_MAX_OPTIONS"
              data-testid="field-option-add"
              @click="addOption()"
            >
              <Plus class="size-4" /> Add option
            </Button>
          </div>
          <p v-if="optionsError" role="alert" class="text-xs text-destructive">{{ optionsError }}</p>
          <p v-if="removalNote" role="status" class="rounded-md bg-amber-100 px-3 py-2 text-xs text-amber-900 dark:bg-amber-950 dark:text-amber-200" data-testid="field-removal">
            {{ removalNote }}
          </p>
        </fieldset>

        <DialogFooter>
          <Button
            v-if="field"
            type="button"
            variant="ghost"
            class="text-destructive hover:bg-destructive/10 hover:text-destructive sm:mr-auto sm:-ml-2 dark:hover:bg-destructive/15"
            data-testid="field-delete"
            @click="emit('remove', field)"
          >
            <Trash2 class="size-4" /> Delete field
          </Button>
          <Button type="button" variant="outline" @click="open = false">Cancel</Button>
          <Button type="submit" variant="highlight" :disabled="loading" data-testid="field-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            {{ field ? "Save" : "Add field" }}
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
</template>
