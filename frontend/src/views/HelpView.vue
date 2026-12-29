<script setup lang="ts">
import { computed, markRaw, nextTick, ref, shallowRef, watch, type Component } from "vue";
import { useRoute } from "vue-router";
import { ArrowLeft, ArrowRight, BookOpen } from "@lucide/vue";
import HelpAsk from "@/help/HelpAsk.vue";
import { HELP_PAGES, HELP_TOPICS, helpTopic } from "@/help/topics";
import { headingAnchor } from "@/help/search";
import { usePageTitle } from "@/composables/usePageTitle";
import ErrorState from "@/components/common/ErrorState.vue";
import { APP_NAME } from "@/router/title";
import { versionLabel } from "@/lib/version";

/** The in-app help (#65): `/help` lists the topics, `/help/<topic>` shows one. */
const route = useRoute();
const topic = computed(() => (route.params.topic ? helpTopic(route.params.topic) : undefined));
const unknown = computed(() => !!route.params.topic && !topic.value);
const page = shallowRef<Component | null>(null);
const pageFailed = ref(false);
const article = ref<HTMLElement | null>(null);

/** Loads the topic's page; the one place that scrolls to its section once it is in the page. */
async function loadPage() {
  const t = topic.value;
  page.value = null; // never the last topic's text under this topic's title
  pageFailed.value = false;
  if (!t) return;
  let loaded: Component;
  try {
    loaded = (await HELP_PAGES[t.slug]()).default;
  } catch {
    // Offline, or an older tab after a deploy changed the file names.
    if (topic.value === t) pageFailed.value = true;
    return;
  }
  if (topic.value !== t) return; // another topic was opened meanwhile
  page.value = markRaw(loaded);
  await nextTick();
  // Headings get ids, so an answer of the Ask box (#125) can link to its section.
  article.value?.querySelectorAll("h3").forEach((h) => (h.id = headingAnchor(h.textContent ?? "")));
  showHash();
}
watch(topic, loadPage, { immediate: true });

/** Scrolls to the section in the address (`/help/archive#auto-archive`) and marks it for a moment. */
function showHash() {
  let id = "";
  try {
    id = decodeURIComponent(route.hash.slice(1));
  } catch {
    return; // a malformed address (#%E0): nothing to scroll to
  }
  const heading = id ? article.value?.querySelector<HTMLElement>(`[id="${CSS.escape(id)}"]`) : null;
  if (!heading) return;
  heading.scrollIntoView({ block: "start" });
  heading.classList.add("help-target");
  setTimeout(() => heading.classList.remove("help-target"), 2000);
}
// Another section of the same page (a new topic scrolls once it has loaded, in loadPage).
watch(
  () => [route.params.topic, route.hash] as const,
  ([t, hash], [before]) => t === before && hash && void nextTick(showHash),
);

// The layout's <main> scrolls, not the window, so the router's scroll handling doesn't reach it:
// another topic starts at the top.
const root = ref<HTMLElement | null>(null);
watch(
  () => route.params.topic,
  () => {
    const scroller = root.value?.closest("main");
    if (scroller) scroller.scrollTop = 0;
  },
);
const index = computed(() => HELP_TOPICS.findIndex((t) => t.slug === topic.value?.slug));
const next = computed(() => (index.value >= 0 ? HELP_TOPICS[index.value + 1] : undefined));
/** Topic numbers in reading order, as on a contents page: 01, 02, ... */
const number = (i: number) => String(i + 1).padStart(2, "0");
usePageTitle(computed(() => (topic.value ? `${topic.value.title} · Help` : "Help")));
</script>

<template>
  <!-- A documentation layout: the topics as a contents list on the left (wide screens), the page on the
       right at a readable measure. No h1 here: the layout's top bar has it. -->
  <div class="mx-auto flex w-full gap-12 px-4 pt-6 pb-16 sm:px-8 sm:pt-10" :class="topic || unknown ? 'max-w-6xl' : 'max-w-5xl'">
    <nav v-if="topic || unknown" class="hidden w-60 shrink-0 xl:block" aria-label="Help topics">
      <div class="sticky top-0">
        <RouterLink
          to="/help"
          class="mb-3 flex items-center gap-2 rounded-lg px-2 py-1 text-sm font-semibold outline-none hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80"
        >
          <BookOpen class="size-4 text-muted-foreground" aria-hidden="true" /> Help
        </RouterLink>
        <ul class="space-y-0.5 text-sm">
          <li v-for="(t, i) in HELP_TOPICS" :key="t.slug">
            <RouterLink
              :to="`/help/${t.slug}`"
              :class="[
                'relative flex gap-2.5 rounded-lg px-2 py-1.5 leading-snug transition-colors outline-none focus-visible:ring-3 focus-visible:ring-ring/80',
                t.slug === topic?.slug
                  ? 'bg-card font-medium text-foreground shadow-card'
                  : 'text-muted-foreground hover:bg-accent/60 hover:text-foreground',
              ]"
              :aria-current="t.slug === topic?.slug ? 'page' : undefined"
            >
              <span
                class="mt-px w-5 shrink-0 font-mono text-[11px] leading-5"
                :class="t.slug === topic?.slug ? 'text-foreground' : 'text-muted-foreground'"
                aria-hidden="true"
              >{{ number(i) }}</span>
              {{ t.title }}
              <span v-if="t.slug === topic?.slug" class="absolute inset-y-2 -left-px w-0.75 rounded-full bg-ring" aria-hidden="true" />
            </RouterLink>
          </li>
        </ul>
      </div>
    </nav>

    <!-- enter-children (#168): the index, and each topic (keyed), fade in when they open. -->
    <section ref="root" class="enter-children min-w-0 flex-1" data-testid="help">
      <template v-if="unknown">
        <h2 class="page-title" data-testid="help-title">There is no help page here</h2>
        <p class="mt-3 text-sm text-muted-foreground"><RouterLink to="/help" class="underline decoration-ring decoration-2 underline-offset-2 hover:text-foreground">See all help topics</RouterLink></p>
      </template>

      <template v-else-if="topic">
        <div :key="topic.slug" class="max-w-[70ch]">
          <RouterLink
            to="/help"
            class="-ml-2 mb-4 inline-flex h-8 items-center gap-1.5 rounded-lg px-2 text-sm text-muted-foreground transition-colors outline-none hover:bg-accent hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80 xl:hidden"
          >
            <ArrowLeft class="size-4" /> All help topics
          </RouterLink>
          <HelpAsk compact @same-page="showHash" />
          <p class="mt-8 font-mono text-xs text-muted-foreground" aria-hidden="true">{{ number(index) }} / {{ number(HELP_TOPICS.length - 1) }}</p>
          <h2 class="page-title mt-1" data-testid="help-title">{{ topic.title }}</h2>
          <p class="mt-2 text-base text-muted-foreground">{{ topic.summary }}</p>
          <div class="mt-6 mb-8 h-px bg-border" />
          <ErrorState v-if="pageFailed" message="This help page couldn't be loaded." @retry="loadPage" />
          <!-- Sized up from the comment-sized .rich-text default: this is reading text. -->
          <article v-else ref="article" class="rich-text help-page">
            <component :is="page" />
          </article>
          <RouterLink
            v-if="next"
            :to="`/help/${next.slug}`"
            class="group mt-12 flex items-center justify-between gap-4 rounded-xl border bg-card p-5 shadow-card transition-shadow outline-none hover:shadow-lift focus-visible:ring-3 focus-visible:ring-ring/80"
            data-testid="help-next"
          >
            <span class="min-w-0">
              <span class="block text-xs font-medium text-muted-foreground">Next</span>
              <span class="mt-0.5 block font-display text-lg font-semibold">{{ next.title }}</span>
            </span>
            <ArrowRight class="size-5 shrink-0 text-muted-foreground transition-transform group-hover:translate-x-0.5 group-hover:text-foreground motion-reduce:transition-none" aria-hidden="true" />
          </RouterLink>
        </div>
      </template>

      <template v-else>
        <div class="max-w-3xl">
          <h2 class="page-title" data-testid="help-title">Help</h2>
          <p class="mt-2 text-base text-muted-foreground">What the app can do and how to use it. Ask a question, or pick a topic.</p>
          <HelpAsk class="mt-8" @same-page="showHash" />
        </div>
        <ul class="mt-10 grid gap-3 sm:grid-cols-2" data-testid="help-topics">
          <li v-for="(t, i) in HELP_TOPICS" :key="t.slug">
            <RouterLink
              :to="`/help/${t.slug}`"
              class="group flex h-full gap-4 rounded-xl border bg-card p-5 shadow-card transition-shadow outline-none hover:shadow-lift focus-visible:ring-3 focus-visible:ring-ring/80"
            >
              <span class="mt-1 font-mono text-xs text-muted-foreground" aria-hidden="true">{{ number(i) }}</span>
              <span class="min-w-0 flex-1">
                <span class="block font-display text-base font-semibold">{{ t.title }}</span>
                <span class="mt-1 block text-sm text-muted-foreground">{{ t.summary }}</span>
              </span>
              <ArrowRight class="mt-1 size-4 shrink-0 text-muted-foreground opacity-0 transition group-hover:translate-x-0.5 group-hover:opacity-100 group-focus-visible:opacity-100 motion-reduce:transition-none" aria-hidden="true" />
            </RouterLink>
          </li>
        </ul>
        <!-- Which version this installation runs (#167): worth giving when asking about a problem. -->
        <div class="mt-10 flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted-foreground">
          <p class="tabular-nums" data-testid="help-version">{{ APP_NAME }} version {{ versionLabel }}</p>
          <!-- Made by the build (licences.ts, #241): a file, not a page of the app. -->
          <a href="/licences.txt" target="_blank" rel="noopener" class="underline underline-offset-2 hover:text-foreground" data-testid="help-licences">Open source licences</a>
        </div>
      </template>
    </section>
  </div>
</template>
