<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { useRouter } from "vue-router";
import { useEventListener } from "@vueuse/core";
import { ListboxFilter } from "reka-ui";
import { Loader2, Search } from "@lucide/vue";
import { Badge } from "@/components/ui/badge";
import { CommandDialog, CommandGroup, CommandItem, CommandList } from "@/components/ui/command";
import { resultPath, searchService, type SearchResult } from "@/services/search";
import { toApiError } from "@/lib/apiError";

/**
 * Ctrl/Cmd+K (#33): type a key (MKT-12, mkt12) or words from a title or description, Enter opens the
 * ticket. The server ranks the results; nothing is filtered again here (a key like "mkt12" isn't in the text).
 */
const open = defineModel<boolean>("open", { default: false });
const router = useRouter();

const query = ref("");
const results = ref<SearchResult[]>([]);
const loading = ref(false);
const failed = ref<string | null>(null);
const searched = ref("");

useEventListener(window, "keydown", (e: KeyboardEvent) => {
  if ((e.metaKey || e.ctrlKey) && !e.altKey && !e.shiftKey && e.key.toLowerCase() === "k") {
    e.preventDefault();
    open.value = !open.value;
  }
});

let timer: ReturnType<typeof setTimeout> | undefined;
let controller: AbortController | undefined;
function cancel() {
  clearTimeout(timer);
  controller?.abort();
  controller = undefined;
}
onBeforeUnmount(cancel);

watch(query, (value) => {
  cancel();
  const q = value.trim();
  if (!q) {
    results.value = [];
    searched.value = "";
    loading.value = false;
    failed.value = null;
    return;
  }
  loading.value = true;
  timer = setTimeout(async () => {
    const mine = (controller = new AbortController());
    try {
      const found = await searchService.search(q, mine.signal);
      if (controller !== mine) return;
      results.value = found;
      searched.value = q;
      failed.value = null;
    } catch (err) {
      if (controller !== mine || mine.signal.aborted) return;
      failed.value = toApiError(err).message;
      results.value = []; // an old list under the error would open tickets for text no longer asked
      searched.value = "";
    } finally {
      if (controller === mine) loading.value = false;
    }
  }, 200);
});

watch(open, (isOpen) => {
  if (isOpen) return;
  cancel();
  query.value = "";
});

function go(result: SearchResult) {
  open.value = false;
  void router.push(resultPath(result));
}

const empty = computed(() => !loading.value && !failed.value && searched.value && results.value.length === 0);
</script>

<template>
  <CommandDialog v-model:open="open" title="Search tickets" description="Find a ticket by key, title or description">
    <div class="flex h-11 items-center gap-2 border-b px-3">
      <Loader2 v-if="loading" class="size-4 shrink-0 animate-spin opacity-50" />
      <Search v-else class="size-4 shrink-0 opacity-50" />
      <ListboxFilter
        v-model="query"
        auto-focus
        placeholder="Search tickets: SOC-12, a title, words from a description"
        aria-label="Search tickets"
        class="flex h-10 w-full bg-transparent py-3 text-sm outline-hidden placeholder:text-muted-foreground"
        data-testid="quick-jump-input"
      />
    </div>
    <CommandList class="max-h-[min(60vh,420px)]">
      <CommandGroup v-if="results.length">
      <CommandItem
        v-for="r in results"
        :key="r.id"
        :value="r.id"
        class="flex flex-col items-start gap-0.5 py-2"
        :data-testid="`quick-jump-${r.key}`"
        @select="go(r)"
      >
        <div class="flex w-full min-w-0 items-center gap-2">
          <span class="shrink-0 font-mono text-xs text-muted-foreground">{{ r.key }}</span>
          <span class="truncate font-medium">{{ r.title }}</span>
          <Badge v-if="r.isArchived" variant="secondary" class="ml-auto shrink-0">Archived</Badge>
        </div>
        <span class="w-full truncate text-xs text-muted-foreground">
          {{ r.boardName }} · {{ r.columnName }}<template v-if="r.snippet"> · {{ r.snippet }}</template>
        </span>
      </CommandItem>
      </CommandGroup>
    </CommandList>
    <p v-if="!query.trim()" class="px-4 py-6 text-center text-sm text-muted-foreground">
      Type a ticket key or words to search the boards you can see.
    </p>
    <p v-else-if="failed" class="px-4 py-6 text-center text-sm text-destructive" role="alert">{{ failed }}</p>
    <p v-else-if="empty" class="px-4 py-6 text-center text-sm text-muted-foreground" data-testid="quick-jump-empty">
      No tickets match “{{ searched }}”.
    </p>
  </CommandDialog>
</template>
