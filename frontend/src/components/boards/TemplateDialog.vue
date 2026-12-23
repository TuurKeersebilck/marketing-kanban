<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Dialog, DialogDescription, DialogFooter, DialogHeader, DialogScrollContent, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { descriptionTemplateService, TEMPLATE_MAX_NAME, type DescriptionTemplate } from "@/services/descriptionTemplates";
import { TICKET_MAX_DESCRIPTION } from "@/services/tickets";
import { lazyComponent } from "@/lib/lazyComponent";

const DescriptionEditor = lazyComponent(() => import("@/components/tickets/DescriptionEditor.vue"));

/** Add a description template, or change one (#192). */
const props = defineProps<{
  boardId: string;
  /** The one to change; null adds one. */
  template: DescriptionTemplate | null;
}>();
const open = defineModel<boolean>("open", { required: true });
const emit = defineEmits<{
  saved: [template: DescriptionTemplate];
  /** Someone else deleted it meanwhile: the list on screen is out of date. */
  stale: [];
}>();
const toast = useAppToast();

const name = ref("");
const body = ref<string | null>(null);
const revision = ref(0);
const touched = ref(false);
/** Something was typed: a click beside the dialog or Escape doesn't throw it away. */
const changed = ref(false);

const { execute: save, loading, error } = useApiCall((n: string, text: string) =>
  props.template
    ? descriptionTemplateService.update(props.boardId, props.template.id, n, text)
    : descriptionTemplateService.create(props.boardId, n, text));

watch(open, (isOpen) => {
  if (!isOpen) return;
  name.value = props.template?.name ?? "";
  body.value = props.template?.body ?? null;
  revision.value++;
  touched.value = changed.value = false;
  error.value = null;
}, { immediate: true });

function keepOpen(event: Event) {
  if (changed.value) event.preventDefault();
}

const nameError = computed(() => {
  if (touched.value && !name.value.trim()) return "Enter a name.";
  if (error.value?.code === "TEMPLATE_NAME_TAKEN") return error.value.message;
  return error.value?.fieldErrors.name?.[0] ?? null;
});
const bodyError = computed(() => {
  if (touched.value && !body.value) return "Write the text a description starts with.";
  if ((body.value?.length ?? 0) > TICKET_MAX_DESCRIPTION) return "This text is too long.";
  return error.value?.fieldErrors.body?.[0] ?? null;
});
const formError = computed(() =>
  error.value && error.value.code !== "TEMPLATE_NAME_TAKEN" && !Object.keys(error.value.fieldErrors).length ? error.value.message : null,
);

const isGone = computed(() => error.value?.code === "TEMPLATE_NOT_FOUND");

async function submit() {
  if (loading.value) return;
  touched.value = true;
  error.value = null;
  if (nameError.value || bodyError.value || !body.value) return;
  const isNew = !props.template;
  const saved = await save(name.value.trim(), body.value);
  if (!saved) {
    if (isGone.value) emit("stale");
    return;
  }
  emit("saved", saved);
  open.value = false;
  toast.success(`Template ${saved.name} ${isNew ? "added" : "saved"}`);
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogScrollContent class="sm:max-w-2xl" data-testid="template-dialog" @interact-outside="keepOpen" @escape-key-down="keepOpen">
      <DialogHeader>
        <DialogTitle>{{ template ? "Edit template" : "Add template" }}</DialogTitle>
        <DialogDescription>
          {{ template ? "Tickets that started from it keep their own text." : "A ticket without a description offers it as a start." }}
        </DialogDescription>
      </DialogHeader>

      <form class="flex min-w-0 flex-col gap-5" novalidate @submit.prevent="submit">
        <p v-if="formError" role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive">
          {{ formError }}
        </p>
        <div class="flex flex-col gap-1.5">
          <Label for="template-name">Name</Label>
          <Input
            id="template-name"
            v-model="name"
            :maxlength="TEMPLATE_MAX_NAME"
            placeholder="Newsletter"
            autocomplete="off"
            :aria-invalid="!!nameError"
            :aria-describedby="nameError ? 'template-name-error' : undefined"
            data-testid="template-name"
            @input="changed = true"
          />
          <p v-if="nameError" id="template-name-error" class="text-xs text-destructive">{{ nameError }}</p>
        </div>
        <div class="flex min-w-0 flex-col gap-1.5">
          <span class="text-sm leading-none font-medium">Text</span>
          <DescriptionEditor
            framed
            label="Text of the template"
            placeholder="Headings, a checklist, questions to answer…"
            class="[&_.ProseMirror]:min-h-48"
            :content="body"
            :revision="revision"
            :editable="true"
            @update:content="(html) => { body = html; changed = true; }"
          />
          <p v-if="bodyError" role="alert" class="text-xs text-destructive">{{ bodyError }}</p>
          <p v-else class="text-xs text-muted-foreground">Images can't be part of a template: they belong to one ticket.</p>
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" @click="open = false">Cancel</Button>
          <Button type="submit" variant="highlight" :disabled="loading" data-testid="template-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            {{ template ? "Save" : "Add template" }}
          </Button>
        </DialogFooter>
      </form>
    </DialogScrollContent>
  </Dialog>
</template>
