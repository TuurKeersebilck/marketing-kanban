<script setup lang="ts">
import SettingsSection from "@/components/settings/SettingsSection.vue";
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
import { RESTORABLE } from "@/lib/deletions";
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
const loadError = ref<string | null>(null);
/** What is typed in each name field; only a save (or a no-op edit) overwrites it. */
const drafts = reactive<Record<string, string>>({});

/** The server's order (it sorts by the normalized name in the database), so this list matches the chips. */
async function load() {
  const id = props.boardId;
  try {
    const list = await labelService.list(id);
    if (id !== props.boardId) return;
    labels.value = list;
    for (const l of list) if (drafts[l.id] === undefined) drafts[l.id] = l.name;
    loadError.value = null;
  } catch (err) {
    if (id === props.boardId) loadError.value = toApiError(err).message;
  } finally {
    if (id === props.boardId) loaded.value = true;
  }
}
watch(() => props.boardId, () => {
  loaded.value = false;
  void load();
}, { immediate: true });

/**
 * One change at a time, in order. Each sends the label as it is by then (a rename saved just before a
 * colour pick is kept), and the list is read again afterwards for the server's order.
 */
const busy = ref(false);
let queue: Promise<void> = Promise.resolve();
let pending = 0;
function enqueue(action: () => Promise<void>) {
  pending++;
  busy.value = true;
  // Each action handles its own errors; the catch only keeps the chain going.
  queue = queue.then(action).catch(() => undefined).then(async () => {
    if (--pending === 0) {
      await load();
      busy.value = false;
    }
  });
  return queue;
}

/** A saved label replaces its old self at once (the next queued change reads it); the order follows the reload. */
function apply(saved: Label) {
  labels.value = labels.value.map((l) => (l.id === saved.id ? saved : l));
}

function saveName(id: string) {
  const label = labels.value.find((l) => l.id === id);
  if (!label) return;
  const name = (drafts[id] ?? "").trim();
  if (!name || name === label.name) {
    drafts[id] = label.name; // emptied or unchanged: show the saved name, trimmed
    return;
  }
  void enqueue(async () => {
    const latest = labels.value.find((l) => l.id === id) ?? label;
    try {
      const saved = await labelService.update(props.boardId, id, name, latest.color);
      apply(saved);
      drafts[id] = saved.name;
      toast.success(`Label renamed to ${saved.name}`); // it saves on blur: say that it did (#90)
    } catch (err) {
      toast.error(toApiError(err).message);
      drafts[id] = latest.name;
    }
  });
}

function saveColor(id: string, color: LabelColor) {
  void enqueue(async () => {
    const latest = labels.value.find((l) => l.id === id);
    if (!latest || latest.color === color) return;
    try {
      apply(await labelService.update(props.boardId, id, latest.name, color));
    } catch (err) {
      toast.error(toApiError(err).message);
    }
  });
}

const newName = ref("");
const newColor = ref<LabelColor>("Blue");
const newError = ref<string | null>(null);
function add() {
  const name = newName.value.trim();
  newError.value = name ? null : "Enter a name.";
  if (!name) return;
  void enqueue(async () => {
    try {
      const created = await labelService.create(props.boardId, name, newColor.value);
      drafts[created.id] = created.name;
      if (newName.value.trim() === name) newName.value = "";
    } catch (err) {
      const error = toApiError(err);
      if (error.code === "LABEL_NAME_TAKEN") newError.value = error.message;
      else toast.error(error.message);
    }
  });
}

/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const deleteTarget = ref<Label | null>(null);
const confirmOpen = ref(false);
function askDelete(label: Label) {
  deleteTarget.value = label;
  confirmOpen.value = true;
}
function remove() {
  const target = deleteTarget.value;
  if (!target) return;
  void enqueue(async () => {
    try {
      await labelService.remove(props.boardId, target.id);
      toast.success(`${target.name} deleted`);
    } catch (err) {
      toast.error(toApiError(err).message);
    }
  });
}
</script>

<template>
  <SettingsSection
    title="Labels"
    description="Everyone on the board can put these on tickets. Names are unique on the board."
    flush
    data-testid="board-labels-settings"
  >
    <p v-if="loadError" class="px-4 py-4 text-sm text-destructive sm:px-5" data-testid="labels-error">
      {{ loadError }} <button type="button" class="underline" @click="load">Try again</button>
    </p>
    <p v-else-if="loaded && !labels.length" class="px-4 py-5 text-sm text-muted-foreground sm:px-5" data-testid="no-labels">No labels yet.</p>
    <ul v-if="labels.length" class="flex flex-col divide-y">
      <li v-for="label in labels" :key="label.id" class="flex flex-wrap items-center gap-x-3 gap-y-2 px-4 py-3 sm:flex-nowrap sm:px-5" :data-testid="`label-row-${label.name}`">
        <span :class="['w-24 shrink-0 truncate rounded-md px-2 py-0.5 text-xs font-medium', LABEL_CHIP_CLASSES[label.color]]">{{ label.name }}</span>
        <Input
          v-model="drafts[label.id]"
          :maxlength="LABEL_MAX_NAME"
          class="h-8 min-w-0 flex-1 basis-32"
          :aria-label="`Name of ${label.name}`"
          data-testid="label-name"
          @blur="saveName(label.id)"
          @keydown.enter.prevent="($event.target as HTMLInputElement).blur()"
        />
        <Select :model-value="label.color" @update:model-value="(v) => saveColor(label.id, v as LabelColor)">
          <SelectTrigger size="sm" class="ml-[6.75rem] w-32 sm:ml-0" :aria-label="`Colour of ${label.name}`" data-testid="label-color">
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

    <form
      v-if="!loadError"
      class="flex flex-wrap items-start gap-x-3 gap-y-2 bg-muted/40 px-4 py-3.5 sm:flex-nowrap sm:px-5"
      :class="labels.length || loaded ? 'border-t' : ''"
      novalidate
      data-testid="add-label-form"
      @submit.prevent="add"
    >
      <Plus class="mt-2 size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
      <div class="flex min-w-0 flex-1 basis-40 flex-col gap-1">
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
        <SelectTrigger size="sm" class="ml-7 w-32 sm:ml-0" aria-label="New label colour" data-testid="new-label-color">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          <SelectItem v-for="c in LABEL_COLORS" :key="c" :value="c">
            <span :class="['size-2.5 rounded-full', LABEL_SWATCH_CLASSES[c]]" aria-hidden="true" />{{ c }}
          </SelectItem>
        </SelectContent>
      </Select>
      <Button type="submit" size="sm" variant="outline" :disabled="busy" data-testid="add-label">
        Add label
      </Button>
    </form>

    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete {{ deleteTarget?.name }}?</AlertDialogTitle>
          <AlertDialogDescription>It is removed from every ticket that has it. {{ RESTORABLE }}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction data-testid="confirm-delete-label" @click="remove">Delete</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </SettingsSection>
</template>
