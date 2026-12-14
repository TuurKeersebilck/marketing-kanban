<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { useRouter } from "vue-router";
import { Loader2 } from "@lucide/vue";
import BoardMark from "@/components/common/BoardMark.vue";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { useWorkspaceStore } from "@/stores/workspace";
import { boardService, isValidPrefix, suggestPrefix } from "@/services/boards";

const open = defineModel<boolean>("open", { required: true });

const router = useRouter();
const toast = useAppToast();
const workspace = useWorkspaceStore();

const name = ref("");
const prefix = ref("");
/** The prefix follows the name until the user types one themselves. */
const prefixEdited = ref(false);
const touched = ref(false);

const { execute: create, loading, error } = useApiCall((n: string, p: string) => boardService.create(n, p));

watch(open, (isOpen) => {
  if (!isOpen) return;
  name.value = "";
  prefix.value = "";
  prefixEdited.value = false;
  touched.value = false;
  error.value = null;
});

watch(name, (value) => {
  if (!prefixEdited.value) prefix.value = suggestPrefix(value);
});

function onPrefixInput(value: string | number) {
  prefixEdited.value = true;
  // Letters A to Z only, removed before uppercasing: "ı".toUpperCase() would turn into "I".
  prefix.value = String(value).replace(/[^A-Za-z]/g, "").toUpperCase().slice(0, 6);
}

const nameError = computed(() => {
  if (touched.value && !name.value.trim()) return "Enter a name.";
  return error.value?.fieldErrors.name?.[0] ?? null;
});
const prefixError = computed(() => {
  if (touched.value && !isValidPrefix(prefix.value)) return "Use 2 to 6 letters, A to Z.";
  if (error.value?.code === "PREFIX_TAKEN") return error.value.message;
  return error.value?.fieldErrors.prefix?.[0] ?? null;
});
const formError = computed(() =>
  error.value && error.value.code !== "PREFIX_TAKEN" && Object.keys(error.value.fieldErrors).length === 0
    ? error.value.message
    : null,
);

async function submit() {
  touched.value = true;
  if (nameError.value || !isValidPrefix(prefix.value) || loading.value) return;
  error.value = null;
  const board = await create(name.value.trim(), prefix.value);
  if (!board) return;
  workspace.upsertBoard(board);
  open.value = false;
  toast.success(`Board ${board.name} created`);
  await router.push(`/b/${board.prefix}`);
}
</script>

<template>
  <Dialog v-model:open="open">
    <DialogContent class="sm:max-w-md">
      <DialogHeader>
        <DialogTitle>Create board</DialogTitle>
        <DialogDescription>
          Tickets on this board are numbered with its prefix, like {{ isValidPrefix(prefix) ? prefix : "MKT" }}-001.
        </DialogDescription>
      </DialogHeader>

      <form class="flex flex-col gap-5" novalidate @submit.prevent="submit">
        <!-- A preview of the board as the sidebar and ticket keys will show it. -->
        <div class="flex items-center gap-3 rounded-xl bg-muted/60 px-3.5 py-3" aria-hidden="true" data-testid="create-board-preview">
          <BoardMark :prefix="isValidPrefix(prefix) ? prefix : '?'" class="size-9 rounded-lg text-xs" />
          <span class="min-w-0 flex-1 truncate font-display text-base font-semibold" :class="name.trim() ? '' : 'text-muted-foreground'">
            {{ name.trim() || "New board" }}
          </span>
          <span class="shrink-0 rounded-md bg-card px-1.5 py-0.5 font-mono text-xs text-muted-foreground shadow-card">
            {{ isValidPrefix(prefix) ? prefix : "MKT" }}-001
          </span>
        </div>
        <p
          v-if="formError"
          role="alert"
          class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive"
        >
          {{ formError }}
        </p>
        <div class="flex flex-col gap-1.5">
          <Label for="board-name">Name</Label>
          <Input
            id="board-name"
            v-model="name"
            maxlength="100"
            placeholder="Social media"
            :aria-invalid="!!nameError"
            data-testid="board-name"
          />
          <p v-if="nameError" class="text-xs text-destructive">{{ nameError }}</p>
        </div>
        <div class="flex flex-col gap-1.5">
          <Label for="board-prefix">Prefix</Label>
          <Input
            id="board-prefix"
            :model-value="prefix"
            maxlength="6"
            class="w-32 font-mono tracking-wider uppercase"
            placeholder="SOC"
            :aria-invalid="!!prefixError"
            data-testid="board-prefix"
            @update:model-value="onPrefixInput"
          />
          <p v-if="prefixError" class="text-xs text-destructive" data-testid="prefix-error">{{ prefixError }}</p>
          <p v-else class="text-xs text-muted-foreground">2 to 6 letters. It can't change once the board has tickets.</p>
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" @click="open = false">Cancel</Button>
          <Button type="submit" variant="highlight" :disabled="loading" data-testid="create-board-submit">
            <Loader2 v-if="loading" class="size-4 animate-spin" />
            Create board
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
</template>
