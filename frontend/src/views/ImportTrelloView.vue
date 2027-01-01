<script setup lang="ts">
import { computed, nextTick, ref, shallowRef, useTemplateRef } from "vue";
import { RouterLink } from "vue-router";
import { CircleCheck, FileUp, Info, Loader2 } from "@lucide/vue";
import NewBoardFields from "@/components/boards/NewBoardFields.vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import PersonPicker from "@/components/imports/PersonPicker.vue";
import { Button } from "@/components/ui/button";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { useApiCall } from "@/composables/useApiCall";
import { describeCounts, describeNotes, plural } from "@/lib/trelloNotes";
import { COLUMN_CATEGORY_LABELS, isValidPrefix, type ColumnCategory } from "@/services/boards";
import { IMPORT_MAX_BYTES, importService, type TrelloImport, type TrelloOptions, type TrelloPreview } from "@/services/imports";
import type { UserLookup } from "@/services/users";
import { useWorkspaceStore } from "@/stores/workspace";

/** A new board from a Trello export (#255): choose the file, check what comes along, and what it became. */
const CATEGORIES = { Backlog: "Backlog", ...COLUMN_CATEGORY_LABELS } as Record<ColumnCategory, string>;

const workspace = useWorkspaceStore();
const file = shallowRef<File | null>(null);
const preview = shallowRef<TrelloPreview | null>(null);
const result = shallowRef<TrelloImport | null>(null);
const name = ref("");
const prefix = ref("");
const touched = ref(false);
const categories = ref<Record<string, ColumnCategory>>({});
const people = ref<Record<string, UserLookup | null>>({});

const { execute: read, loading: reading, error: readError } = useApiCall((f: File) => importService.previewTrello(f));
const { execute: send, loading: importing, error } = useApiCall((f: File, options: TrelloOptions) => importService.trello(f, options));

const fields = useTemplateRef<InstanceType<typeof NewBoardFields>>("fields");
const heading = useTemplateRef<HTMLElement>("heading");
/** Another step takes the place of the one that had the focus. */
async function toTop() {
  await nextTick();
  heading.value?.focus();
}

const tooLarge = ref(false);
const dragging = ref(false);
async function choose(chosen: File | undefined) {
  if (!chosen || reading.value) return;
  readError.value = null;
  tooLarge.value = chosen.size > IMPORT_MAX_BYTES;
  if (tooLarge.value) return;
  const found = await read(chosen);
  if (!found) return;
  file.value = chosen;
  name.value = found.name;
  prefix.value = "";
  touched.value = false;
  error.value = null;
  categories.value = Object.fromEntries(found.lists.map((l) => [l.id, l.suggested]));
  people.value = Object.fromEntries(found.members.map((m) => [m.id, null]));
  preview.value = found;
  await toTop();
}
function onPicked(event: Event) {
  const input = event.target as HTMLInputElement;
  void choose(input.files?.[0]);
  input.value = ""; // the same file again is a change too
}
function onDrop(event: DragEvent) {
  dragging.value = false;
  void choose(event.dataTransfer?.files[0]);
}
function another() {
  preview.value = result.value = null;
  void toTop();
}

const chosen = computed(() => Object.values(categories.value));
const twoBacklogs = computed(() => chosen.value.filter((c) => c === "Backlog").length > 1);
/** What every board has, and the import adds when no list is it. */
const added = computed(() => [
  ...(chosen.value.includes("Backlog") ? [] : ["No list is the backlog: the board gets an empty one."]),
  ...(chosen.value.includes("Done") ? [] : ["No list is done: the board gets a Done column at the end."]),
]);
const notes = computed(() => {
  if (!preview.value) return [];
  // The server counted with its own suggestions for the lists.
  const extra = (category: ColumnCategory) => (category === "Done" ? 0 : 1);
  const dueDatesDone = preview.value.lists.reduce(
    (sum, list) => sum + list.dueDatesDone * (extra(categories.value[list.id]!) - extra(list.suggested)), preview.value.notes.dueDatesDone);
  return describeNotes({ ...preview.value.notes, dueDatesDone });
});
const total = computed(() => (preview.value ? preview.value.tickets + preview.value.archived : 0));
/** What isn't shown next to the name or the prefix. */
const formError = computed(() => {
  if (!error.value || error.value.code === "PREFIX_TAKEN") return null;
  const { name: _name, prefix: _prefix, ...others } = error.value.fieldErrors;
  return Object.values(others)[0]?.[0] ?? (Object.keys(error.value.fieldErrors).length ? null : error.value.message);
});

async function submit() {
  touched.value = true;
  if (!file.value || importing.value || twoBacklogs.value || !name.value.trim() || !isValidPrefix(prefix.value)) {
    if (!name.value.trim()) fields.value?.focusName();
    else if (!isValidPrefix(prefix.value)) fields.value?.focusPrefix();
    return;
  }
  const made = await send(file.value, {
    name: name.value.trim(),
    prefix: prefix.value,
    columns: Object.entries(categories.value).map(([listId, category]) => ({ listId, category })),
    members: Object.entries(people.value).flatMap(([memberId, user]) => (user ? [{ memberId, userId: user.id }] : [])),
  });
  if (!made) {
    if (error.value?.code === "PREFIX_TAKEN") fields.value?.focusPrefix();
    return;
  }
  workspace.upsertBoard(made.board);
  result.value = made;
  await toTop();
}
</script>

<template>
  <div class="page-container gap-8">
    <header class="space-y-2">
      <h1 ref="heading" tabindex="-1" class="page-title outline-none">{{ result ? "Your board is ready" : "Import from Trello" }}</h1>
      <p v-if="!preview" class="max-w-2xl text-muted-foreground">Make a new board from a board in Trello, with its lists, cards, labels and comments. Nothing changes in Trello.</p>
      <p v-else-if="!result" class="max-w-2xl text-muted-foreground">Check how your board will look. Nothing is saved until you import it.</p>
    </header>

    <template v-if="result">
      <section class="flex max-w-2xl flex-col gap-4 rounded-xl bg-card p-5 shadow-card" data-testid="import-result">
        <p class="flex items-start gap-3"><CircleCheck class="mt-0.5 size-5 shrink-0 text-status-done" aria-hidden="true" /><span><strong class="font-semibold">{{ result.board.name }}</strong> has {{ describeCounts(result) }}.</span></p>
        <div v-if="describeNotes(result.notes, result.shortenedTexts).length" class="text-sm">
          <h2 class="font-semibold">What is different from Trello</h2>
          <ul class="mt-2 list-disc space-y-1 pl-5 text-muted-foreground"><li v-for="note in describeNotes(result.notes, result.shortenedTexts)" :key="note">{{ note }}</li></ul>
        </div>
      </section>
      <div class="flex flex-wrap gap-2">
        <Button variant="highlight" as-child data-testid="import-open"><RouterLink :to="`/b/${result.board.prefix}`">Open the board</RouterLink></Button>
        <Button variant="outline" @click="another">Import another board</Button>
      </div>
    </template>

    <template v-else-if="!preview">
      <section class="max-w-2xl space-y-3 text-sm">
        <h2 class="text-base font-semibold">First get the file from Trello</h2>
        <ol class="list-decimal space-y-1 pl-5 text-muted-foreground">
          <li>Open the board in Trello, and then its menu (<strong class="font-medium text-foreground">⋯</strong>, top right).</li>
          <li>Choose <strong class="font-medium text-foreground">Print, export and share</strong>.</li>
          <li>Choose <strong class="font-medium text-foreground">Export as JSON</strong> and save the page as a file.</li>
        </ol>
      </section>
      <section
        :class="['flex max-w-2xl flex-col items-center gap-3 rounded-xl border-2 border-dashed px-6 py-12 text-center transition-colors', dragging && 'border-ring bg-highlight/15']"
        data-testid="import-drop"
        @dragover.prevent="dragging = true"
        @dragleave="dragging = false"
        @drop.prevent="onDrop"
      >
        <FileUp class="size-7 text-muted-foreground" stroke-width="1.75" aria-hidden="true" />
        <Button as-child variant="highlight" :class="['focus-within:ring-3 focus-within:ring-ring/80', reading && 'pointer-events-none opacity-50']">
          <label>
            <Loader2 v-if="reading" class="size-4 animate-spin" aria-hidden="true" />{{ reading ? "Reading the file..." : "Choose the file" }}
            <input type="file" accept=".json,application/json" class="sr-only" :disabled="reading" data-testid="import-file" @change="onPicked" />
          </label>
        </Button>
        <p class="text-sm text-muted-foreground"><span class="max-sm:hidden">or drop it here. </span>25 MB at most.</p>
        <p v-if="tooLarge || readError" role="alert" class="max-w-md text-sm text-destructive" data-testid="import-read-error">{{ tooLarge ? "This file is larger than 25 MB." : readError!.message }}</p>
      </section>
    </template>

    <form v-else class="flex max-w-2xl flex-col gap-10" novalidate data-testid="import-form" @submit.prevent="submit">
      <section class="flex flex-col gap-5">
        <h2 class="text-lg font-semibold">The board</h2>
        <NewBoardFields ref="fields" v-model:name="name" v-model:prefix="prefix" :touched="touched" :error="error" />
      </section>

      <section v-if="preview.lists.length" class="flex flex-col gap-3">
        <div>
          <h2 class="text-lg font-semibold">Lists</h2>
          <p class="text-sm text-muted-foreground">Each list becomes a column. Say what it is for, so the app knows when a ticket is done.</p>
        </div>
        <ul class="divide-y rounded-xl bg-card shadow-card">
          <li v-for="list in preview.lists" :key="list.id" class="flex items-center gap-3 px-4 py-2.5">
            <StatusGlyph :category="categories[list.id]!" />
            <span class="min-w-0 flex-1"><span class="block truncate text-sm font-medium">{{ list.name }}</span><span class="text-xs text-muted-foreground">{{ plural(list.cards, "card") }}</span></span>
            <Select v-model="categories[list.id]" :disabled="importing">
              <SelectTrigger size="sm" class="w-34 shrink-0" :aria-label="`What ${list.name} is for`" :data-testid="`import-list-${list.id}`"><SelectValue /></SelectTrigger>
              <SelectContent><SelectItem v-for="(label, category) in CATEGORIES" :key="category" :value="category">{{ label }}</SelectItem></SelectContent>
            </Select>
          </li>
        </ul>
        <p v-if="twoBacklogs" role="alert" class="text-sm text-destructive" data-testid="import-two-backlogs">Only one list can be the backlog. Choose something else for the others.</p>
        <p v-for="line in added" v-else :key="line" class="text-sm text-muted-foreground">{{ line }}</p>
      </section>

      <section v-if="preview.members.length" class="flex flex-col gap-3">
        <div>
          <h2 class="text-lg font-semibold">People</h2>
          <p class="text-sm text-muted-foreground">Who is who here? Everyone you choose becomes a member of the new board and gets an email about that. Cards of the others have nobody assigned, and their comments are posted by you, saying someone else wrote them. Nobody hears about each ticket, but reminders about due dates start as for any other.</p>
        </div>
        <ul class="divide-y rounded-xl bg-card shadow-card">
          <li v-for="member in preview.members" :key="member.id" class="flex gap-x-4 gap-y-2 px-4 py-2.5 max-sm:flex-col sm:items-center">
            <span class="min-w-0 flex-1"><span class="block truncate text-sm font-medium">{{ member.name }}</span><span class="text-xs text-muted-foreground">{{ [member.cards && plural(member.cards, "card"), member.comments && plural(member.comments, "comment")].filter(Boolean).join(", ") }}</span></span>
            <div class="w-full shrink-0 sm:w-64" :data-testid="`import-member-${member.id}`"><PersonPicker v-model="people[member.id]!" :label="member.name" :disabled="importing" /></div>
          </li>
        </ul>
      </section>

      <section class="flex flex-col gap-3">
        <h2 class="text-lg font-semibold">What comes along</h2>
        <p class="text-sm" data-testid="import-counts">{{ describeCounts(preview) }}.</p>
        <div v-if="notes.length" class="flex gap-3 rounded-xl bg-muted/60 px-4 py-3 text-sm" data-testid="import-notes">
          <Info class="mt-0.5 size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
          <ul class="space-y-1.5"><li v-for="note in notes" :key="note">{{ note }}</li></ul>
        </div>
      </section>

      <div class="flex flex-col gap-3">
        <p v-if="formError" role="alert" class="rounded-md border border-destructive/30 bg-destructive/10 px-3 py-2 text-sm text-destructive" data-testid="import-error">{{ formError }}</p>
        <p v-if="twoBacklogs" class="text-sm text-destructive" data-testid="import-blocked">Only one list can be the backlog: see Lists above.</p>
        <div class="flex flex-wrap gap-2">
          <Button type="submit" variant="highlight" :disabled="importing || twoBacklogs" data-testid="import-submit">
            <Loader2 v-if="importing" class="size-4 animate-spin" aria-hidden="true" />{{ importing ? "Importing..." : `Import ${plural(total, "ticket")}` }}
          </Button>
          <Button type="button" variant="outline" :disabled="importing" @click="another">Choose another file</Button>
        </div>
      </div>
    </form>
  </div>
</template>
