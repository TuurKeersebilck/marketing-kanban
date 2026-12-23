<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Copy, Trash2 } from "@lucide/vue";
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
import { Dialog, DialogDescription, DialogHeader, DialogScrollContent, DialogTitle } from "@/components/ui/dialog";
import { Skeleton } from "@/components/ui/skeleton";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { FEEDBACK_QUESTIONS, FEEDBACK_TYPES, feedbackText } from "@/lib/feedback";
import { fullDateTime } from "@/lib/relativeTime";
import { copyText } from "@/lib/ticketLink";
import type { ApiError } from "@/lib/apiError";
import { feedbackService, type FeedbackReport, type FeedbackRow } from "@/services/feedback";

/** One report in full (#198): read it, copy it, mark it as done or delete it. */
const props = defineProps<{ row: FeedbackRow | null }>();
const open = defineModel<boolean>("open", { required: true });
/** Done, reopened, deleted, or gone already: the lists are out of date. */
const emit = defineEmits<{ changed: [] }>();
const toast = useAppToast();

const report = ref<FeedbackReport | null>(null);
const { execute: read, error: readError } = useApiCall(feedbackService.get);
/** This report's own: a slow request for one opened before can fail later. */
const error = ref<ApiError | null>(null);
const gone = computed(() => error.value?.code === "FEEDBACK_NOT_FOUND");
async function load() {
  const id = props.row?.id;
  if (!id) return;
  report.value = null;
  error.value = null;
  const loaded = await read(id);
  if (props.row?.id !== id) return;
  if (loaded) {
    report.value = loaded;
    return;
  }
  error.value = readError.value;
  if (gone.value) emit("changed");
}
watch(() => (open.value ? props.row?.id : undefined), (id) => id && void load(), { immediate: true });

/** What didn't work is said in a toast; when someone else deleted it, the list is read again as well. */
const { execute: send, loading: sending, error: sendError } = useApiCall(async (action: () => Promise<void>) => {
  await action();
  return true;
}, { errorToast: true });
async function run(id: string, action: () => Promise<void>, message: string) {
  const ok = await send(action);
  if (!ok && sendError.value?.code !== "FEEDBACK_NOT_FOUND") return;
  if (ok) toast.success(message);
  if (props.row?.id === id) open.value = false; // not another one, opened in the meantime
  emit("changed");
}
function setDone(done: boolean) {
  const id = report.value?.id;
  if (id) void run(id, () => feedbackService.setDone(id, done), done ? "Marked as done" : "Opened again");
}

async function copy() {
  if (!report.value) return;
  if (await copyText(feedbackText(report.value))) toast.success("Copied, without who sent it");
  else toast.error("Couldn't copy. Select the text and copy it yourself.");
}

const confirmOpen = ref(false);
function remove() {
  const id = report.value?.id;
  if (id) void run(id, () => feedbackService.remove(id), "Report deleted");
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogScrollContent class="sm:max-w-2xl" data-testid="feedback-dialog">
      <DialogHeader class="min-w-0 pr-8 text-left">
        <DialogTitle class="leading-snug wrap-anywhere">{{ row?.summary }}</DialogTitle>
        <DialogDescription v-if="row">
          {{ FEEDBACK_TYPES[row.type] }} · {{ row.reporter }} · {{ fullDateTime(row.createdAt) }}<template v-if="report"> · version {{ report.appVersion }}</template>
        </DialogDescription>
      </DialogHeader>

      <div v-if="error" role="alert" class="flex flex-wrap items-center justify-between gap-2 text-sm text-destructive">
        {{ error.message }}
        <Button v-if="!gone" variant="outline" size="sm" @click="load">Try again</Button>
      </div>
      <div v-else-if="!report" class="flex flex-col gap-3" aria-busy="true">
        <Skeleton class="h-3.5 w-32" />
        <Skeleton class="h-5 w-full" />
        <Skeleton class="h-3.5 w-32" />
        <Skeleton class="h-5 w-3/4" />
      </div>
      <template v-else>
        <dl class="flex min-w-0 flex-col gap-4">
          <div v-for="a in report.answers" :key="a.question" class="min-w-0">
            <dt class="text-xs font-medium text-muted-foreground">{{ FEEDBACK_QUESTIONS[a.question] }}</dt>
            <dd class="mt-1 text-sm leading-relaxed wrap-anywhere whitespace-pre-wrap">{{ a.text }}</dd>
          </div>
        </dl>
        <p class="rounded-lg bg-muted/60 px-3 py-2 text-xs text-pretty text-muted-foreground">
          <strong class="font-medium text-foreground">Copy as text</strong> leaves out who sent it. Read the rest for names and other private details before you post it anywhere public.
        </p>
        <div class="flex flex-col-reverse gap-2 sm:flex-row sm:items-center">
          <Button variant="ghost" class="text-destructive hover:text-destructive sm:mr-auto sm:-ml-3" :disabled="sending" data-testid="feedback-delete" @click="confirmOpen = true">
            <Trash2 class="size-4" /> Delete
          </Button>
          <Button variant="outline" data-testid="feedback-copy" @click="copy"><Copy class="size-4" /> Copy as text</Button>
          <Button :variant="report.isDone ? 'outline' : 'highlight'" :disabled="sending" data-testid="feedback-done" @click="setDone(!report.isDone)">
            {{ report.isDone ? "Reopen" : "Mark as done" }}
          </Button>
        </div>
      </template>

      <AlertDialog v-model:open="confirmOpen">
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Delete this report?</AlertDialogTitle>
            <AlertDialogDescription>It is gone for every admin. To keep it out of the way, mark it as done instead. This can't be undone.</AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction class="bg-destructive text-white hover:bg-destructive/90" data-testid="feedback-delete-confirm" @click="remove">Delete report</AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </DialogScrollContent>
  </Dialog>
</template>
