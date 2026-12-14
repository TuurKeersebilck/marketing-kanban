<script setup lang="ts">
import { computed, ref, shallowRef, watch } from "vue";
import { useRoute, useRouter } from "vue-router";
import { refDebounced } from "@vueuse/core";
import { ArrowRight, Search, X } from "@lucide/vue";
import { HELP_SOURCES, HELP_TOPICS } from "@/help/topics";
import { roleSentences } from "@/help/roleRows";
import { Input } from "@/components/ui/input";
import { createHelpSearch, passagesOf, type HelpAnswer, type HelpPassage } from "@/help/search";

/**
 * The Ask box at the top of the help (#125): type a question, get the best-matching paragraphs of the
 * help pages, each linking to its place. Word matching in the browser, no AI and no server. The pages
 * are read the first time someone types.
 */
const router = useRouter();
const route = useRoute();
const question = ref("");
const debounced = refDebounced(question, 150);
const search = shallowRef<ReturnType<typeof createHelpSearch> | null>(null);
let loading: Promise<void> | null = null;

const emit = defineEmits<{ samePage: [] }>();
/** compact: the smaller box above a topic page; the full one is the hero of the help index. */
defineProps<{ compact?: boolean }>();
const failed = ref(false);

function load() {
  failed.value = false;
  loading ??= Promise.all(
    HELP_TOPICS.map(async (t) => passagesOf(t.slug, t.title, (await HELP_SOURCES[t.slug]()).default, { rolestable: roleSentences })),
  ).then(
    (pages) => void (search.value = createHelpSearch(pages.flat())),
    () => {
      loading = null; // the next keystroke tries again
      failed.value = true;
    },
  );
  return loading;
}

// Answers follow typing after a pause, but clearing the box hides them at once.
const asked = computed(() => (question.value.trim() ? debounced.value.trim() : ""));
const answers = computed<HelpAnswer[]>(() => (asked.value && search.value ? search.value.ask(asked.value) : []));
watch(question, (q) => q.trim() && void load());
// Following an answer (or any help link) shows that page, not the answers above it.
watch(
  () => route.fullPath,
  () => (question.value = ""),
);

const linkTo = (p: HelpPassage) => ({ path: `/help/${p.topic}`, hash: p.anchor ? `#${p.anchor}` : "" });
const where = (p: HelpPassage) => (p.heading ? `${p.topicTitle} › ${p.heading}` : p.topicTitle);

/** An answer on the address already open: the router does nothing, so the page scrolls itself. */
function onSamePage(p: HelpPassage): boolean {
  if (router.resolve(linkTo(p)).fullPath !== route.fullPath) return false;
  question.value = "";
  emit("samePage");
  return true;
}

/** Enter: the first answer to what is in the box now, not to the debounced text shown. */
async function openFirst(e: KeyboardEvent) {
  // Nothing typed: nothing to open, so nothing to fetch either.
  if (e.isComposing || !question.value.trim()) return;
  await load();
  const first = search.value?.ask(question.value.trim())[0];
  if (first && !onSamePage(first.passage)) void router.push(linkTo(first.passage));
}
</script>

<template>
  <div data-testid="help-ask">
    <label for="help-ask" :class="compact ? 'sr-only' : 'mb-2 block text-sm font-medium'">Ask a question</label>
    <div class="relative">
      <Search
        class="pointer-events-none absolute top-1/2 -translate-y-1/2 text-muted-foreground"
        :class="compact ? 'left-3 size-4' : 'left-4 size-5'"
        aria-hidden="true"
      />
      <Input
        id="help-ask"
        v-model="question"
        type="search"
        autocomplete="off"
        :maxlength="200"
        placeholder="For example: how do I archive a ticket?"
        :class="[
          '[&::-webkit-search-cancel-button]:hidden',
          compact ? 'h-10 pr-10 pl-9' : 'h-12 rounded-xl pr-12 pl-12 text-base md:text-base',
        ]"
        aria-describedby="help-ask-hint"
        data-testid="help-ask-input"
        @keydown.enter.prevent="openFirst($event)"
        @keydown.esc="question = ''"
      />
      <button
        v-if="question"
        type="button"
        class="absolute top-1/2 flex size-8 -translate-y-1/2 items-center justify-center rounded-lg text-muted-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none"
        :class="compact ? 'right-1' : 'right-2'"
        aria-label="Clear the question"
        @click="question = ''"
      >
        <X class="size-4" aria-hidden="true" />
      </button>
    </div>
    <p id="help-ask-hint" class="mt-2 text-xs text-muted-foreground" :class="compact ? 'sr-only' : ''">
      Searches these help pages for the parts that answer it.
    </p>

    <!-- Always in the page: screen readers announce changes inside a live region, not a new one. -->
    <div aria-live="polite">
      <p v-if="failed && asked" class="mt-3 rounded-xl border border-dashed p-4 text-sm text-muted-foreground" data-testid="help-ask-failed">
        The help pages couldn't be loaded. Check the connection and type again.
      </p>
      <div v-else-if="asked && search" class="mt-3" data-testid="help-ask-results">
        <ul v-if="answers.length" class="overflow-hidden rounded-xl border bg-card shadow-lift">
          <li v-for="a in answers" :key="a.passage.section + a.passage.text" class="border-t first:border-t-0">
            <RouterLink
              :to="linkTo(a.passage)"
              class="group block p-4 transition-colors outline-none hover:bg-muted/50 focus-visible:bg-muted/50 focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:ring-inset"
              data-testid="help-answer"
              @click="onSamePage(a.passage)"
            >
              <span class="mb-1 block text-xs font-medium text-muted-foreground">{{ where(a.passage) }}</span>
              <span class="block text-sm leading-relaxed">
                <template v-for="(part, i) in a.parts" :key="i">
                  <mark
                    v-if="part.hit"
                    class="rounded-sm bg-highlight/70 px-0.5 text-highlight-foreground dark:bg-highlight/20 dark:text-highlight"
                  >{{ part.text }}</mark>
                  <template v-else>{{ part.text }}</template>
                </template>
              </span>
              <span class="mt-2 inline-flex items-center gap-1 text-xs font-medium text-foreground">
                Read more <ArrowRight class="size-3.5 transition-transform group-hover:translate-x-0.5 motion-reduce:transition-none" aria-hidden="true" />
              </span>
            </RouterLink>
          </li>
        </ul>
        <p v-else class="rounded-xl border border-dashed p-4 text-sm text-muted-foreground" data-testid="help-ask-none">
          Nothing in the help matches that. Try other words, or pick a topic.
        </p>
      </div>
    </div>
  </div>
</template>
