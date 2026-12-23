<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Pencil, Plus, Trash2 } from "@lucide/vue";
import TemplateDialog from "@/components/boards/TemplateDialog.vue";
import SettingsSection from "@/components/settings/SettingsSection.vue";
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
import { Skeleton } from "@/components/ui/skeleton";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { RESTORABLE } from "@/lib/deletions";
import { htmlText } from "@/lib/htmlText";
import { descriptionTemplateService, TEMPLATE_MAX_PER_BOARD, type DescriptionTemplate } from "@/services/descriptionTemplates";

/** Board settings → Description templates (#192): texts people can start a ticket's description from. */
const props = defineProps<{ boardId: string }>();
const toast = useAppToast();

const templates = ref<DescriptionTemplate[] | null>(null);
const { execute: read, error } = useApiCall(descriptionTemplateService.list);
/** The server's order, also after a change. */
async function load() {
  const boardId = props.boardId;
  const loaded = await read(boardId);
  if (loaded && boardId === props.boardId) templates.value = loaded;
}
watch(() => props.boardId, () => {
  templates.value = null;
  void load();
}, { immediate: true });

const full = computed(() => (templates.value?.length ?? 0) >= TEMPLATE_MAX_PER_BOARD);
const dialogOpen = ref(false);
const editing = ref<DescriptionTemplate | null>(null);
function openDialog(template: DescriptionTemplate | null) {
  editing.value = template;
  dialogOpen.value = true;
}

/** Kept apart from the dialog's open flag: AlertDialogAction closes the dialog before its click runs. */
const deleteTarget = ref<DescriptionTemplate | null>(null);
const confirmOpen = ref(false);
function askDelete(template: DescriptionTemplate) {
  deleteTarget.value = template;
  confirmOpen.value = true;
}
const { execute: sendRemove } = useApiCall(async (boardId: string, id: string) => {
  await descriptionTemplateService.remove(boardId, id);
  return true;
}, { errorToast: true });
async function remove() {
  const target = deleteTarget.value;
  if (!target) return;
  if (await sendRemove(props.boardId, target.id)) toast.success(`Template ${target.name} deleted`);
  await load(); // also when it was gone already
}
</script>

<template>
  <SettingsSection
    title="Description templates"
    description="A text to start from, for tickets that need the same information each time. A ticket without a description offers them."
    flush
    data-testid="board-templates"
  >
    <div v-if="error" role="alert" class="flex flex-wrap items-center justify-between gap-2 px-4 py-3.5 text-sm text-destructive sm:px-5">
      {{ error.message }}
      <Button variant="outline" size="sm" @click="load">Try again</Button>
    </div>
    <div v-else-if="!templates" class="flex flex-col gap-3 px-4 py-4 sm:px-5" aria-busy="true">
      <Skeleton class="h-4 w-40" />
      <Skeleton class="h-4 w-64 max-w-full" />
    </div>
    <p v-else-if="!templates.length" class="px-4 py-4 text-sm text-muted-foreground sm:px-5" data-testid="templates-none">
      None yet. Think of the headings or the checklist you'd otherwise type again for every newsletter, campaign or request.
    </p>
    <ul v-else class="flex flex-col divide-y">
      <li v-for="template in templates" :key="template.id" class="flex items-center gap-1 py-2.5 pr-3 pl-4 sm:pl-5" :data-testid="`template-row-${template.name}`">
        <div class="mr-2 min-w-0 flex-1">
          <p class="text-sm font-medium wrap-anywhere">{{ template.name }}</p>
          <p class="truncate text-xs text-muted-foreground">{{ htmlText(template.body) }}</p>
        </div>
        <Button variant="ghost" size="icon" class="size-8 shrink-0" :aria-label="`Edit ${template.name}`" data-testid="template-edit" @click="openDialog(template)">
          <Pencil class="size-4" />
        </Button>
        <Button variant="ghost" size="icon" class="size-8 shrink-0" :aria-label="`Delete ${template.name}`" data-testid="template-delete" @click="askDelete(template)">
          <Trash2 class="size-4" />
        </Button>
      </li>
    </ul>
    <div class="flex flex-wrap items-center gap-x-3 gap-y-1 border-t bg-muted/40 px-4 py-3 sm:px-5">
      <Button variant="outline" size="sm" :disabled="full || !templates" data-testid="template-add" @click="openDialog(null)">
        <Plus class="size-4" /> Add template
      </Button>
      <p v-if="full" class="text-xs text-muted-foreground">A board can have {{ TEMPLATE_MAX_PER_BOARD }} templates.</p>
    </div>

    <TemplateDialog v-model:open="dialogOpen" :board-id="boardId" :template="editing" @saved="load" @stale="load" />
    <AlertDialog v-model:open="confirmOpen">
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Delete the template {{ deleteTarget?.name }}?</AlertDialogTitle>
          <AlertDialogDescription>Tickets that started from it keep their text. {{ RESTORABLE }}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel>Cancel</AlertDialogCancel>
          <AlertDialogAction class="bg-destructive text-white hover:bg-destructive/90" data-testid="template-delete-confirm" @click="remove">Delete template</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </SettingsSection>
</template>
