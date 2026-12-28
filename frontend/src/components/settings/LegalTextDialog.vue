<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Loader2 } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { Dialog, DialogDescription, DialogFooter, DialogHeader, DialogScrollContent, DialogTitle } from "@/components/ui/dialog";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { htmlText } from "@/lib/htmlText";
import { lazyComponent } from "@/lib/lazyComponent";
import { LEGAL_MAX_LENGTH, LEGAL_TITLES, legalService, type LegalKind, type LegalText } from "@/services/legal";

const DescriptionEditor = lazyComponent(() => import("@/components/tickets/DescriptionEditor.vue"));

/** Write or paste the privacy notice or the terms (#239). Saved with a button, because it is public at once. */
const props = defineProps<{
  kind: LegalKind;
  /** The text there is; null when there is none yet. */
  text: LegalText | null;
}>();
const open = defineModel<boolean>("open", { required: true });
const emit = defineEmits<{ saved: [texts: LegalText[]] }>();
const toast = useAppToast();

const body = ref<string | null>(null);
const revision = ref(0);
const touched = ref(false);
/** When the text in the editor was last changed: the server refuses to overwrite a newer one. */
let startedFrom: string | null = null;
/** Something was typed or pasted: a click beside the dialog or Escape doesn't throw it away. */
const changed = ref(false);

const { execute: save, loading, error } = useApiCall((kind: LegalKind, html: string | null, changedAt: string | null) =>
  legalService.save(kind, html, changedAt));

watch(open, (isOpen) => {
  if (!isOpen) return;
  body.value = props.text?.body ?? null;
  startedFrom = props.text?.changedAt ?? null;
  revision.value++;
  touched.value = changed.value = false;
  error.value = null;
}, { immediate: true });

/** Only spaces and empty lines is no text: the server sees it that way too, and would take the page away. */
function onContent(html: string | null) {
  body.value = html && (htmlText(html) || html.includes("<hr")) ? html : null;
  changed.value = true;
}

function keepOpen(event: Event) {
  if (changed.value) event.preventDefault();
}

const title = computed(() => LEGAL_TITLES[props.kind]);
/** Saving nothing where there was a text takes its page away. */
const removes = computed(() => !!props.text && !body.value);
const bodyError = computed(() => {
  if (touched.value && !body.value && !props.text) return "Write or paste the text first.";
  if ((body.value?.length ?? 0) > LEGAL_MAX_LENGTH) return "This text is too long.";
  return error.value?.fieldErrors.body?.[0] ?? null;
});
const formError = computed(() => (error.value && !Object.keys(error.value.fieldErrors).length ? error.value.message : null));

async function submit() {
  if (loading.value) return;
  touched.value = true;
  error.value = null;
  if (bodyError.value) return;
  const removed = removes.value;
  const saved = await save(props.kind, body.value, startedFrom);
  if (!saved) return;
  emit("saved", saved);
  open.value = false;
  toast.success(removed ? `${title.value} removed` : `${title.value} published`);
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogScrollContent class="sm:max-w-3xl" data-testid="legal-dialog" @interact-outside="keepOpen" @escape-key-down="keepOpen">
      <DialogHeader>
        <DialogTitle>{{ title }}</DialogTitle>
        <DialogDescription>As soon as you save, anyone can read this at /{{ kind }}, also without an account.</DialogDescription>
      </DialogHeader>

      <form class="flex min-w-0 flex-col gap-5" novalidate @submit.prevent="submit">
        <p v-if="formError" role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive">
          {{ formError }}
        </p>
        <div class="flex min-w-0 flex-col gap-1.5">
          <DescriptionEditor
            framed
            basic
            :label="title"
            placeholder="Paste your text here, or write it…"
            class="[&_.ProseMirror]:min-h-64"
            :content="body"
            :revision="revision"
            :editable="true"
            @update:content="onContent"
          />
          <p v-if="bodyError" role="alert" class="text-xs text-destructive" data-testid="legal-error">{{ bodyError }}</p>
          <p v-else-if="removes" class="text-xs text-muted-foreground" data-testid="legal-removes">Without a text, the page and the links to it go away.</p>
          <p v-else class="text-xs text-muted-foreground">Headings, lists and links stay when you paste. A table becomes a few lines per row, and images are left out: check the result before you save.</p>
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" @click="open = false">Cancel</Button>
          <Button type="submit" :variant="removes ? 'destructive' : 'highlight'" :disabled="loading" data-testid="legal-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            {{ removes ? "Remove" : "Save and publish" }}
          </Button>
        </DialogFooter>
      </form>
    </DialogScrollContent>
  </Dialog>
</template>
