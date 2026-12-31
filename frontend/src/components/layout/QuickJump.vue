<script setup lang="ts">
import { computed, defineComponent, onBeforeUnmount, ref, watch, type PropType } from "vue";
import { useRouter } from "vue-router";
import { useEventListener } from "@vueuse/core";
import { injectListboxRootContext, ListboxFilter } from "reka-ui";
import { CornerDownLeft, Loader2, MessageSquare, Search } from "@lucide/vue";
import { Badge } from "@/components/ui/badge";
import BoardMark from "@/components/common/BoardMark.vue";
import { CommandDialog, CommandGroup, CommandItem, CommandList } from "@/components/ui/command";
import { resultPath, searchService, type SearchResult } from "@/services/search";
import { toApiError } from "@/lib/apiError";

/**
 * Ctrl/Cmd+K (#33): type a key (MKT-12, mkt12) or words from a title, description or comment, Enter opens
 * the ticket. The server ranks the results; nothing is filtered again here (a key like "mkt12" isn't in the text).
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

/** Chosen with the arrow keys since the text changed: it stays selected when results come in, and Enter opens it at once. */
let chosen = false;
/** Enter was pressed before the results were there: the best match opens when they are. */
let enterWaits = false;
/** Before the list sees the key. */
function onKeydown(e: KeyboardEvent) {
  if (e.isComposing) return; // confirming an IME candidate
  if (e.key === "ArrowDown" || e.key === "ArrowUp") chosen = results.value.length > 0;
  if (e.key !== "Enter" || !loading.value || chosen || e.ctrlKey || e.metaKey || e.altKey) return;
  // The list still shows the results of the text before.
  e.preventDefault();
  e.stopPropagation();
  enterWaits = true;
}

watch(query, (value) => {
  cancel();
  chosen = enterWaits = false;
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
      if (enterWaits && found[0]) go(found[0]);
      enterWaits = false;
    } catch (err) {
      if (controller !== mine || mine.signal.aborted) return;
      failed.value = toApiError(err).message;
      results.value = []; // an old list under the error would open tickets for text no longer asked
      searched.value = "";
      enterWaits = false;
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

/**
 * Selects the best match when results come in. The list does that itself while typing, but then they aren't there yet.
 * A component, because only one inside the list can reach it.
 */
const SelectFirst = defineComponent({
  props: { of: { type: Array as PropType<SearchResult[]>, required: true } },
  setup(props) {
    const list = injectListboxRootContext();
    watch(() => props.of, () => {
      if (!chosen || !list.highlightedElement.value) list.highlightFirstItem(); // none: the chosen one is gone
    }, { flush: "post" });
    return () => null;
  },
});

function go(result: SearchResult) {
  open.value = false;
  void router.push(resultPath(result));
}

const empty = computed(() => !loading.value && !failed.value && searched.value && results.value.length === 0);
</script>

<template>
  <CommandDialog v-model:open="open" title="Search tickets" description="Find a ticket by key, title, description or comment">
    <div class="flex h-14 items-center gap-3 border-b pr-12 pl-4" @keydown.capture="onKeydown">
      <Loader2 v-if="loading" class="size-5 shrink-0 animate-spin text-muted-foreground" />
      <Search v-else class="size-5 shrink-0 text-muted-foreground" />
      <ListboxFilter
        v-model="query"
        auto-focus
        placeholder="Search tickets: SOC-12, a title, words from a comment"
        aria-label="Search tickets"
        class="flex h-12 w-full min-w-0 bg-transparent text-base outline-hidden placeholder:text-muted-foreground sm:text-[0.9375rem]"
        data-testid="quick-jump-input"
      />
    </div>
    <SelectFirst :of="results" />
    <CommandList class="max-h-[min(60vh,440px)]">
      <CommandGroup v-if="results.length" heading="Tickets">
      <CommandItem
        v-for="r in results"
        :key="r.id"
        :value="r.id"
        class="group/result items-start py-2"
        :data-testid="`quick-jump-${r.key}`"
        @select="go(r)"
      >
        <BoardMark :prefix="r.boardPrefix" class="mt-0.5 size-7 rounded-lg text-[10px]" />
        <div class="flex min-w-0 flex-1 flex-col gap-0.5">
          <div class="flex w-full min-w-0 items-center gap-2">
            <span class="truncate font-medium">{{ r.title }}</span>
            <Badge v-if="r.isArchived" variant="secondary" class="ml-auto shrink-0">Archived</Badge>
          </div>
          <span class="flex w-full min-w-0 items-center gap-1.5 overflow-hidden text-xs whitespace-nowrap text-muted-foreground">
            <span class="shrink-0 font-mono text-foreground/80">{{ r.key }}</span>
            <span aria-hidden="true">·</span>
            <span class="shrink-0">{{ r.boardName }}</span>
            <span aria-hidden="true">·</span>
            <span class="shrink-0">{{ r.columnName }}</span>
          </span>
          <!-- On its own lines: the match is in the middle of it, and next to the board it fell off the end. -->
          <span v-if="r.snippet" class="line-clamp-3 text-xs break-words text-muted-foreground sm:line-clamp-2" :data-testid="`quick-jump-snippet-${r.key}`">
            <span v-if="r.inComment" class="inline-flex items-center gap-1 align-bottom font-medium text-foreground/80"><MessageSquare class="size-3" aria-hidden="true" />Comment:</span>{{ " " }}<span class="italic">{{ r.snippet }}</span>
          </span>
        </div>
        <CornerDownLeft class="mt-1.5 size-3.5 shrink-0 opacity-0 group-data-[highlighted]/result:opacity-100" aria-hidden="true" />
      </CommandItem>
      </CommandGroup>
    </CommandList>
    <div v-if="!query.trim()" class="flex flex-col items-center gap-3 px-6 py-8 text-center">
      <p class="text-sm text-muted-foreground">Type a ticket key or words to search the boards you can see.</p>
      <p class="flex flex-wrap items-center justify-center gap-2 text-xs text-muted-foreground" aria-hidden="true">
        Try
        <span class="rounded-md border bg-card px-1.5 py-0.5 font-mono text-foreground shadow-card">SOC-12</span>
        <span class="rounded-md border bg-card px-1.5 py-0.5 font-mono text-foreground shadow-card">soc12</span>
        <span class="rounded-md border bg-card px-1.5 py-0.5 text-foreground shadow-card">launch video</span>
      </p>
    </div>
    <p v-else-if="failed" class="px-4 py-8 text-center text-sm text-destructive" role="alert">{{ failed }}</p>
    <div v-else-if="empty" class="flex flex-col items-center gap-3 px-6 py-8 text-center" data-testid="quick-jump-empty">
      <svg viewBox="0 0 16 16" class="size-8 text-status-unstarted" aria-hidden="true">
        <circle cx="7" cy="7" r="5" fill="none" stroke="currentColor" stroke-width="1.25" stroke-dasharray="1.9 1.7" />
        <path d="M10.8 10.8 14.5 14.5" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" />
      </svg>
      <p class="text-sm text-muted-foreground">
        No tickets match <span class="font-medium text-foreground">“{{ searched }}”</span>.
      </p>
    </div>
    <div class="hidden items-center gap-4 border-t bg-muted/40 px-4 py-2 text-[11px] text-muted-foreground sm:flex" aria-hidden="true">
      <span class="flex items-center gap-1.5"><kbd class="rounded border bg-card px-1 font-mono">↑</kbd><kbd class="rounded border bg-card px-1 font-mono">↓</kbd> to move</span>
      <span class="flex items-center gap-1.5"><kbd class="rounded border bg-card px-1 font-mono">↵</kbd> to open</span>
      <span class="flex items-center gap-1.5"><kbd class="rounded border bg-card px-1 font-mono">esc</kbd> to close</span>
    </div>
  </CommandDialog>
</template>
