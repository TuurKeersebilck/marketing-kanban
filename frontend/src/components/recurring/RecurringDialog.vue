<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { ChevronDown, Loader2, Repeat } from "@lucide/vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import AssigneeMenu from "@/components/tickets/AssigneeMenu.vue";
import LabelMenu from "@/components/tickets/LabelMenu.vue";
import LabelChips from "@/components/tickets/LabelChips.vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label as FieldLabel } from "@/components/ui/label";
import { Dialog, DialogFooter, DialogHeader, DialogScrollContent, DialogTitle, DialogDescription } from "@/components/ui/dialog";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { PRESETS, dayOfMonth, describeRecurrence, presetOf, ruleOf, weekdayOf, type Preset } from "@/lib/recurrence";
import { WEEKDAYS, recurringService, type Frequency, type RecurringTask, type RecurringTaskInput, type Weekday } from "@/services/recurring";
import { TICKET_PRIORITIES, type TicketPriority, type UserRef } from "@/services/tickets";
import type { Column } from "@/services/boards";
import type { Label } from "@/services/labels";
import { lazyComponent } from "@/lib/lazyComponent";

const DescriptionEditor = lazyComponent(() => import("@/components/tickets/DescriptionEditor.vue"));

const open = defineModel<boolean>("open", { required: true });
const props = defineProps<{
  boardId: string;
  columns: Column[];
  labels: Label[];
  people: UserRef[];
  /** Today in the workspace timezone (YYYY-MM-DD): the default start. */
  today: string;
  /** Editing this template; null for a new one. */
  task: RecurringTask | null;
  /** A new template filled in from a ticket ("Repeat" in the side panel). */
  prefill?: Partial<RecurringTaskInput> | null;
}>();
const emit = defineEmits<{ saved: [task: RecurringTask] }>();
const toast = useAppToast();

const NONE = "none";
const title = ref("");
const description = ref<string | null>(null);
const revision = ref(0);
const columnId = ref("");
const priority = ref<string>(NONE);
const assigneeIds = ref<string[]>([]);
const labelIds = ref<string[]>([]);
const preset = ref<Preset>("weekly");
const frequency = ref<Frequency>("Weekly");
const interval = ref(1);
const weekdays = ref<Weekday[]>([]);
const monthDay = ref(1);
const startDate = ref("");
const endDate = ref("");
const touched = ref(false);
/** Weekdays and month day follow the start date until the user picks them (or the template had them). */
const daysPicked = ref(false);
const monthDayPicked = ref(false);

const { execute: save, loading, error } = useApiCall((input: RecurringTaskInput) =>
  props.task ? recurringService.update(props.boardId, props.task.id, input) : recurringService.create(props.boardId, input),
);

watch(open, (isOpen) => {
  if (!isOpen) return;
  const from = props.task ?? props.prefill ?? {};
  const t = props.task;
  title.value = from.title ?? "";
  description.value = from.description ?? null;
  revision.value++;
  const fallbackColumn = props.columns.find((c) => c.category === "Unstarted") ?? props.columns[0];
  columnId.value = props.columns.some((c) => c.id === from.columnId) ? from.columnId! : (fallbackColumn?.id ?? "");
  priority.value = from.priority ?? NONE;
  assigneeIds.value = t ? t.assignees.map((a) => a.id) : [...(props.prefill?.assigneeIds ?? [])];
  labelIds.value = [...(from.labelIds ?? [])];
  startDate.value = from.startDate ?? props.today;
  endDate.value = from.endDate ?? "";
  frequency.value = from.frequency ?? "Weekly";
  interval.value = from.interval ?? 1;
  preset.value = presetOf(frequency.value, interval.value);
  weekdays.value = from.weekdays?.length ? [...from.weekdays] : [weekdayOf(startDate.value)];
  monthDay.value = from.monthDay ?? dayOfMonth(startDate.value);
  daysPicked.value = !!from.weekdays?.length;
  monthDayPicked.value = from.monthDay != null;
  touched.value = false;
  error.value = null;
});

function onPreset(value: unknown) {
  preset.value = value as Preset;
  ({ frequency: frequency.value, interval: interval.value } = ruleOf(preset.value, { frequency: frequency.value, interval: interval.value }));
}

watch(startDate, (start) => {
  if (!open.value || !/^\d{4}-\d{2}-\d{2}$/.test(start)) return;
  if (!daysPicked.value) weekdays.value = [weekdayOf(start)];
  if (!monthDayPicked.value) monthDay.value = dayOfMonth(start);
});

function toggleDay(day: Weekday) {
  daysPicked.value = true;
  weekdays.value = weekdays.value.includes(day) ? weekdays.value.filter((d) => d !== day) : [...weekdays.value, day];
}

const assignees = computed(() =>
  assigneeIds.value.map((id) => {
    const known = props.people.find((p) => p.id === id);
    // Not assignable any more (disabled, left): still on the template, so name them from it.
    const onTemplate = props.task?.assignees.find((a) => a.id === id);
    return { id, displayName: known?.displayName ?? onTemplate?.displayName ?? "Someone", isDisabled: !known };
  }),
);
const selectedLabels = computed(() => props.labels.filter((l) => labelIds.value.includes(l.id)));
const assigneeNames = computed(() => assignees.value.map((a) => a.displayName).join(", "));

const rule = computed(() => ({
  frequency: frequency.value,
  interval: Number(interval.value) || 1,
  weekdays: frequency.value === "Weekly" ? WEEKDAYS.filter((d) => weekdays.value.includes(d)) : [],
  monthDay: frequency.value === "Monthly" ? Number(monthDay.value) || null : null,
  startDate: startDate.value,
  endDate: endDate.value || null,
}));
const summary = computed(() => (startDate.value ? describeRecurrence(rule.value) : ""));

const fieldError = (field: string) => error.value?.fieldErrors[field]?.[0] ?? null;
const titleError = computed(() => (touched.value && !title.value.trim() ? "Give it a title." : fieldError("title")));
const weekdaysError = computed(() =>
  touched.value && frequency.value === "Weekly" && !weekdays.value.length ? "Choose at least one day." : fieldError("weekdays"),
);
const formError = computed(() => (error.value && !Object.keys(error.value.fieldErrors).length ? error.value.message : null));

async function submit() {
  touched.value = true;
  if (titleError.value || weekdaysError.value || !startDate.value || loading.value) return;
  error.value = null;
  const saved = await save({
    ...rule.value,
    title: title.value.trim(),
    description: description.value,
    columnId: columnId.value,
    priority: priority.value === NONE ? null : (priority.value as TicketPriority),
    assigneeIds: assigneeIds.value,
    labelIds: labelIds.value,
  });
  if (!saved) return;
  toast.success(props.task ? "Recurring ticket saved" : "Recurring ticket created");
  emit("saved", saved);
  open.value = false;
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogScrollContent class="sm:max-w-xl" data-testid="recurring-dialog">
      <DialogHeader>
        <DialogTitle>{{ task ? "Edit recurring ticket" : "New recurring ticket" }}</DialogTitle>
        <DialogDescription>
          A new ticket is created at 06:00 on each date, due that day. Changes here don't touch tickets it already created.
        </DialogDescription>
      </DialogHeader>

      <form class="flex flex-col gap-4" novalidate @submit.prevent="submit">
        <p v-if="formError" role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive">
          {{ formError }}
        </p>

        <div class="flex flex-col gap-1.5">
          <FieldLabel for="recurring-title">Title</FieldLabel>
          <Input id="recurring-title" v-model="title" maxlength="200" :aria-invalid="!!titleError" data-testid="recurring-title" />
          <p v-if="titleError" class="text-xs text-destructive">{{ titleError }}</p>
        </div>

        <fieldset class="flex flex-col gap-3 rounded-xl border bg-muted/30 px-4 pt-2 pb-4">
          <legend class="px-1 font-display text-[15px] font-semibold tracking-tight">Repeats</legend>
          <div class="flex flex-wrap items-end gap-3">
            <div class="flex flex-col gap-1.5">
              <FieldLabel for="recurring-preset">How often</FieldLabel>
              <Select :model-value="preset" @update:model-value="onPreset">
                <SelectTrigger id="recurring-preset" class="w-44" data-testid="recurring-preset"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem v-for="p in PRESETS" :key="p.id" :value="p.id">{{ p.label }}</SelectItem>
                </SelectContent>
              </Select>
            </div>
            <template v-if="preset === 'custom'">
              <div class="flex flex-col gap-1.5">
                <FieldLabel for="recurring-interval">Every</FieldLabel>
                <Input id="recurring-interval" v-model.number="interval" type="number" min="1" max="99" class="w-20" data-testid="recurring-interval" />
              </div>
              <Select v-model="frequency">
                <SelectTrigger class="w-28" aria-label="Unit" data-testid="recurring-unit"><SelectValue /></SelectTrigger>
                <SelectContent>
                  <SelectItem value="Daily">days</SelectItem>
                  <SelectItem value="Weekly">weeks</SelectItem>
                  <SelectItem value="Monthly">months</SelectItem>
                  <SelectItem value="Yearly">years</SelectItem>
                </SelectContent>
              </Select>
            </template>
            <div v-if="frequency === 'Monthly'" class="flex flex-col gap-1.5">
              <FieldLabel for="recurring-monthday">On day</FieldLabel>
              <Input id="recurring-monthday" v-model.number="monthDay" @input="monthDayPicked = true" type="number" min="1" max="31" class="w-20" data-testid="recurring-monthday" />
            </div>
          </div>
          <p v-if="fieldError('interval') || fieldError('monthDay')" class="text-xs text-destructive">
            {{ fieldError("interval") ?? fieldError("monthDay") }}
          </p>

          <div v-if="frequency === 'Weekly'" class="flex flex-col gap-1.5">
            <span class="text-sm font-medium" id="recurring-days">On</span>
            <div class="flex flex-wrap gap-1" role="group" aria-labelledby="recurring-days">
              <Button
                v-for="d in WEEKDAYS"
                :key="d"
                type="button"
                size="sm"
                :variant="weekdays.includes(d) ? 'default' : 'outline'"
                :aria-pressed="weekdays.includes(d)"
                :aria-label="d"
                :data-testid="`recurring-day-${d}`"
                @click="toggleDay(d)"
              >
                {{ d.slice(0, 2) }}
              </Button>
            </div>
            <p v-if="weekdaysError" class="text-xs text-destructive">{{ weekdaysError }}</p>
          </div>

          <div class="flex flex-wrap gap-3">
            <div class="flex flex-col gap-1.5">
              <FieldLabel for="recurring-start">Starts</FieldLabel>
              <Input id="recurring-start" v-model="startDate" type="date" required class="w-40" data-testid="recurring-start" />
            </div>
            <div class="flex flex-col gap-1.5">
              <FieldLabel for="recurring-end">Ends (optional)</FieldLabel>
              <Input id="recurring-end" v-model="endDate" type="date" :min="startDate" class="w-40" data-testid="recurring-end" />
            </div>
          </div>
          <p v-if="fieldError('endDate')" class="text-xs text-destructive">{{ fieldError("endDate") }}</p>
          <p class="flex items-center gap-1.5 text-sm text-muted-foreground" data-testid="recurring-summary"><Repeat class="size-3.5 shrink-0" aria-hidden="true" />{{ summary }}</p>
        </fieldset>

        <div class="grid gap-3 sm:grid-cols-2">
          <div class="flex flex-col gap-1.5">
            <FieldLabel for="recurring-column">Column</FieldLabel>
            <Select v-model="columnId">
              <SelectTrigger id="recurring-column" data-testid="recurring-column"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem v-for="c in columns" :key="c.id" :value="c.id"><StatusGlyph :category="c.category" />{{ c.name }}</SelectItem>
              </SelectContent>
            </Select>
          </div>
          <div class="flex flex-col gap-1.5">
            <FieldLabel for="recurring-priority">Priority</FieldLabel>
            <Select v-model="priority">
              <SelectTrigger id="recurring-priority" data-testid="recurring-priority"><SelectValue /></SelectTrigger>
              <SelectContent>
                <SelectItem :value="NONE">None</SelectItem>
                <SelectItem v-for="p in TICKET_PRIORITIES" :key="p" :value="p">{{ p }}</SelectItem>
              </SelectContent>
            </Select>
          </div>
          <div class="flex flex-col gap-1.5">
            <span class="text-sm font-medium">Assignees</span>
            <AssigneeMenu
              :assignees="assignees"
              :options="people"
              testid="recurring-assignee"
              @toggle="(id, on) => (assigneeIds = on ? [...assigneeIds, id] : assigneeIds.filter((a) => a !== id))"
            >
              <Button type="button" variant="outline" class="justify-between font-normal" data-testid="recurring-assignees">
                <span class="truncate">{{ assigneeNames || "Nobody" }}</span>
                <ChevronDown class="size-4 opacity-50" />
              </Button>
            </AssigneeMenu>
          </div>
          <div class="flex flex-col gap-1.5">
            <span class="text-sm font-medium">Labels</span>
            <LabelMenu
              :selected="selectedLabels"
              :options="labels"
              @toggle="(id, on) => (labelIds = on ? [...labelIds, id] : labelIds.filter((l) => l !== id))"
            >
              <Button type="button" variant="outline" class="h-auto min-h-9 justify-between font-normal" data-testid="recurring-labels">
                <LabelChips v-if="selectedLabels.length" :labels="selectedLabels" />
                <span v-else>None</span>
                <ChevronDown class="size-4 shrink-0 opacity-50" />
              </Button>
            </LabelMenu>
          </div>
        </div>

        <div class="flex flex-col gap-1.5">
          <span class="text-sm font-medium">Description</span>
          <DescriptionEditor framed :content="description" :revision="revision" :editable="true" @update:content="(html) => (description = html)" />
          <p v-if="fieldError('description')" class="text-xs text-destructive">{{ fieldError("description") }}</p>
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" @click="open = false">Cancel</Button>
          <Button type="submit" :disabled="loading" data-testid="recurring-save">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            {{ task ? "Save" : "Create" }}
          </Button>
        </DialogFooter>
      </form>
    </DialogScrollContent>
  </Dialog>
</template>
