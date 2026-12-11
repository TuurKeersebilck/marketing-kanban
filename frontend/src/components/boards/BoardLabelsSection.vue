<script setup lang="ts">
import { reactive, ref, watch } from "vue";
import { Plus, Trash2 } from "@lucide/vue";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useAppToast } from "@/composables/useAppToast";
import { toApiError } from "@/lib/apiError";
import {
  LABEL_CHIP_CLASSES,
  LABEL_COLORS,
  LABEL_MAX_NAME,
  LABEL_SWATCH_CLASSES,
  labelService,
  type Label,
  type LabelColor,
} from "@/services/labels";

const props = defineProps<{ boardId: string }>();
const toast = useAppToast();

const labels = ref<Label[]>([]);
const loaded = ref(false);
/** What is typed in each name field; only a save overwrites it. */
const drafts = reactive<Record<string, string>>({});
const byName = (a: Label, b: Label) => a.name.localeCompare(b.name, undefined, { sensitivity: "base" });

watch(() => props.boardId, async (id) => {
  loaded.value = false;
  try {
    const list = await labelService.list(id);
    if (id !== props.boardId) return;
    labels.value = list;
    for (const l of list) drafts[l.id] = l.name;
  } catch (err) {
    toast.error(toApiError(err).message);
  } finally {
    loaded.value = true;
  }
}, { immediate: true });

function put(label: Label) {
  labels.value = [...labels.value.filter((l) => l.id !== label.id), label].sort(byName);
  drafts[label.id] = label.name;
}

const busy = ref(false);
async function save(label: Label, name: string, color: LabelColor) {
  const trimmed = name.trim();
  if (!trimmed) {
    drafts[label.id] = label.name; // a label always has a name: put the saved one back
    return;
  }
  if (trimmed === label.name && color === label.color) return;
  busy.value = true;
  try {
    put(await labelService.update(props.boardId, label.id, trimmed, color));
  } catch (err) {
    toast.error(toApiError(err).message);
    drafts[label.id] = label.name;
  } finally {
    busy.value = false;
  }
}

const newName = ref("");
const newColor = ref<LabelColor>("Blue");
const newError = ref<string | null>(null);
async function add() {
  const name = newName.value.trim();
  newError.value = name ? null : "Enter a name.";
  if (!name || busy.value) return;
  busy.value = true;
  try {
    put(await labelService.create(props.boardId, name, newColor.value));
    newName.value = "";
  } catch (err) {
    const error = toApiError(err);
    if (error.code === "LABEL_NAME_TAKEN") newError.value = error.message;
    else toast.error(error.message);
  } finally {
    busy.value = false;
  }
}

/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const deleteTarget = ref<Label | null>(null);
const confirmOpen = ref(false);
function askDelete(label: Label) {
  deleteTarget.value = label;
  confirmOpen.value = true;
}
async function remove() {
  const target = deleteTarget.value;
  if (!target) return;
  busy.value = true;
  try {
    await labelService.remove(props.boardId, target.id);
    labels.value = labels.value.filter((l) => l.id !== target.id);
    toast.success(`${target.name} deleted`);
  } catch (err) {
    toast.error(toApiError(err).message);
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <section class="rounded-xl border bg-card p-5" data-testid="board-labels-settings">
    <div class="mb-4">
      <h2 class="font-medium">Labels</h2>
      <p class="text-sm text-muted-foreground">Everyone on the board can put these on tickets. Names are unique on the board.</p>
    </div>

    <p v-if="loaded && !labels.length" class="mb-3 text-sm text-muted-foreground" data-testid="no-labels">No labels yet.</p>
    <ul v-if="labels.length" class="mb-4 flex flex-col divide-y rounded-lg border">
      <li v-for="label in labels" :key="label.id" class="flex flex-wrap items-center gap-2 px-3 py-2.5 sm:flex-nowrap sm:gap-3" :data-testid="`label-row-${label.name}`">
        <span :class="['w-24 truncate rounded px-1.5 py-0.5 text-xs font-medium', LABEL_CHIP_CLASSES[label.color]]">{{ label.name }}</span>
        <Input
          v-model="drafts[label.id]"
          :maxlength="LABEL_MAX_NAME"
          class="h-8 min-w-32 flex-1"
          :aria-label="`Name of ${label.name}`"
          data-testid="label-name"
          @blur="save(label, drafts[label.id] ?? '', label.color)"
          @keydown.enter.prevent="($event.target as HTMLInputElement).blur()"
        />
        <Select :model-value="label.color" @update:model-value="(v) => save(label, label.name, v as LabelColor)">
          <SelectTrigger size="sm" class="w-32" :aria-label="`Colour of ${label.name}`" data-testid="label-color">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem v-for="c in LABEL_COLORS" :key="c" :value="c">
              <span :class="['size-2.5 rounded-full', LABEL_SWATCH_CLASSES[c]]" aria-hidden="true" />{{ c }}
            </SelectItem>
          </SelectContent>
        </Select>
        <Button variant="ghost" size="icon" class="size-8" :aria-label="`Delete ${label.name}`" data-testid="label-delete" @click="askDelete(label)">
          <Trash2 class="size-4" />
        </Button>
      </li>
    </ul>

    <form class="flex flex-wrap items-start gap-2 sm:flex-nowrap" novalidate data-testid="add-label-form" @submit.prevent="add">
      <div class="flex min-w-40 flex-1 flex-col gap-1">
        <Input
          v-model="newName"
          :maxlength="LABEL_MAX_NAME"
          placeholder="New label name"
          class="h-8"
          aria-label="New label name"
          :aria-invalid="!!newError"
          data-testid="new-label-name"
        />
        <p v-if="newError" class="text-xs text-destructive" data-testid="new-label-error">{{ newError }}</p>
      </div>
      <Select v-model="newColor">
        <SelectTrigger size="sm" class="w-32" aria-label="New label colour" data-testid="new-label-color">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          <SelectItem v-for="c in LABEL_COLORS" :key="c" :value="c">
            <span :class="['size-2.5 rounded-full', LABEL_SWATCH_CLASSES[c]]" aria-hidden="true" />{{ c }}
          </SelectItem>
        </SelectContent>
      </Select>
      <Button type="submit" size="sm" variant="outline" :disabled="busy" data-testid="add-label">
        <Plus class="size-4" /> Add label
      </Button>
    </form>

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ deleteTarget?.name }}?</AlertDialogTitle>
          <AlertDialogDescription>It is removed from every ticket that has it. This can't be undone.</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="confirm-delete-label" @click="remove">Delete</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </section>
</template>
