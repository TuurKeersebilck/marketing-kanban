<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import { Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import ErrorState from "@/components/common/ErrorState.vue";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { boardService, MAX_AUTO_ARCHIVE_DAYS, type AutoArchive } from "@/services/boards";

/** Board setting: archive Done tickets N days after they're done (#68). */
const props = defineProps<{ boardId: string }>();
const toast = useAppToast();

const saved = ref<AutoArchive | null>(null);
const mode = ref<"off" | "on">("off");
const days = ref("30");
const preview = ref<number | null>(null);

const { execute: loadSaved, loading, error: loadError } = useApiCall((id: string) => boardService.getAutoArchive(id));
const { execute: save, loading: saving } = useApiCall(
  (id: string, d: number | null) => boardService.setAutoArchive(id, d),
  { errorToast: true },
);

async function load() {
  const result = await loadSaved(props.boardId);
  if (!result) return;
  saved.value = result;
  mode.value = result.days === null ? "off" : "on";
  if (result.days !== null) days.value = String(result.days);
  preview.value = result.wouldArchive;
}
onMounted(load);

const parsed = computed(() => {
  const n = Number(days.value);
  return Number.isInteger(n) && n >= 1 && n <= MAX_AUTO_ARCHIVE_DAYS ? n : null;
});
const daysError = computed(() =>
  mode.value === "on" && parsed.value === null ? `Choose 1 to ${MAX_AUTO_ARCHIVE_DAYS} days.` : null,
);
const wanted = computed(() => (mode.value === "off" ? null : parsed.value));
const dirty = computed(() => saved.value !== null && wanted.value !== saved.value.days);

// What the chosen value would archive, before saving it. Only the latest answer counts.
let asked = 0;
let timer: ReturnType<typeof setTimeout> | undefined;
watch(wanted, (value) => {
  clearTimeout(timer);
  const ticket = ++asked; // an answer still on its way for an older value no longer counts
  if (saved.value && value === saved.value.days) {
    preview.value = saved.value.wouldArchive; // the saved value: its count came with it
    return;
  }
  if (value === null) {
    preview.value = mode.value === "off" ? 0 : null;
    return;
  }
  preview.value = null; // no old count while the new one loads
  timer = setTimeout(async () => {
    try {
      const result = await boardService.getAutoArchive(props.boardId, value);
      if (ticket === asked) preview.value = result.wouldArchive;
    } catch {
      if (ticket === asked) preview.value = null;
    }
  }, 250);
});

const previewText = computed(() => {
  if (mode.value === "off" || preview.value === null) return null;
  const n = preview.value;
  return n === 0
    ? "The next run would archive nothing yet."
    : `The next run would archive ${n} ${n === 1 ? "ticket" : "tickets"}.`;
});

async function onSave() {
  if (daysError.value) return;
  const result = await save(props.boardId, wanted.value);
  if (!result) return;
  saved.value = result;
  preview.value = result.wouldArchive;
  toast.success(result.days === null ? "Auto-archive turned off" : "Auto-archive saved");
}
</script>

<template>
  <section class="rounded-xl border bg-card p-5" data-testid="board-auto-archive">
    <div class="mb-4">
      <h2 class="font-medium">Auto-archive</h2>
      <p class="text-sm text-muted-foreground">
        Archive tickets automatically some days after they're done. Archived tickets stay on the Archived list and can
        be restored; a restored ticket gets the full number of days again.
      </p>
    </div>
    <div v-if="loading && !saved" class="flex items-center gap-2 text-sm text-muted-foreground">
      <Loader2 class="size-4 animate-spin" /> Loading
    </div>
    <ErrorState v-else-if="loadError && !saved" :message="loadError.message" @retry="load" />
    <form v-else class="flex flex-col gap-3" @submit.prevent="onSave">
      <div class="flex flex-wrap items-end gap-3">
        <div class="flex flex-col gap-1.5">
          <Label for="auto-archive-mode">Archive done tickets</Label>
          <Select v-model="mode">
            <SelectTrigger id="auto-archive-mode" class="w-40" data-testid="auto-archive-mode">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value="off">Never</SelectItem>
              <SelectItem value="on">After some days</SelectItem>
            </SelectContent>
          </Select>
        </div>
        <div v-if="mode === 'on'" class="flex flex-col gap-1.5">
          <Label for="auto-archive-days">Days after done</Label>
          <Input
            id="auto-archive-days"
            v-model="days"
            type="number"
            inputmode="numeric"
            :min="1"
            :max="MAX_AUTO_ARCHIVE_DAYS"
            class="w-28"
            :aria-invalid="!!daysError"
            data-testid="auto-archive-days"
          />
        </div>
        <Button type="submit" :disabled="!dirty || !!daysError || saving" data-testid="auto-archive-save">
          <Loader2 v-if="saving" class="size-4 animate-spin" /> Save
        </Button>
      </div>
      <p v-if="daysError" class="text-xs text-destructive">{{ daysError }}</p>
      <p v-else-if="previewText" class="text-xs text-muted-foreground" data-testid="auto-archive-preview">
        {{ previewText }} Runs every hour; counted in whole days in the workspace's timezone.
      </p>
    </form>
  </section>
</template>
