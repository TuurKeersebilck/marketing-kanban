<script setup lang="ts">
import { computed, markRaw, nextTick, ref, shallowRef, watch, type Component } from "vue";
import { useRoute } from "vue-router";
import { ArrowLeft, ArrowRight } from "@lucide/vue";
import HelpAsk from "@/help/HelpAsk.vue";
import { HELP_PAGES, HELP_TOPICS, helpTopic } from "@/help/topics";
import { headingAnchor } from "@/help/search";
import { usePageTitle } from "@/composables/usePageTitle";
import ErrorState from "@/components/common/ErrorState.vue";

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
const next = computed(() => {
  const i = HELP_TOPICS.findIndex((t) => t.slug === topic.value?.slug);
  return i >= 0 ? HELP_TOPICS[i + 1] : undefined;
});
usePageTitle(computed(() => (topic.value ? `${topic.value.title} · Help` : "Help")));
</script>

<template>
  <div class="mx-auto flex w-full max-w-5xl gap-8 p-4 sm:p-6">
    <nav class="hidden w-56 shrink-0 xl:block" aria-label="Help topics">
      <RouterLink to="/help" class="mb-2 block text-sm font-semibold">Help</RouterLink>
      <ul class="space-y-0.5 text-sm">
        <li v-for="t in HELP_TOPICS" :key="t.slug">
          <RouterLink
            :to="`/help/${t.slug}`"
            :class="['block rounded-md px-2 py-1.5', t.slug === topic?.slug ? 'bg-muted font-medium' : 'text-muted-foreground hover:text-foreground']"
          >
            {{ t.title }}
          </RouterLink>
        </li>
      </ul>
    </nav>

    <section ref="root" class="min-w-0 flex-1" data-testid="help">
      <template v-if="unknown">
        <h2 class="text-xl font-semibold" data-testid="help-title">There is no help page here</h2>
        <p class="mt-2 text-sm text-muted-foreground"><RouterLink to="/help" class="underline">See all help topics</RouterLink></p>
      </template>

      <template v-else-if="topic">
        <HelpAsk class="max-w-prose" @same-page="showHash" />
        <RouterLink to="/help" class="mb-3 inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground xl:hidden">
          <ArrowLeft class="size-4" /> All help topics
        </RouterLink>
        <h2 class="mb-4 text-xl font-semibold" data-testid="help-title">{{ topic.title }}</h2>
        <ErrorState v-if="pageFailed" message="This help page couldn't be loaded." @retry="loadPage" />
        <article v-else ref="article" class="rich-text help-page max-w-prose">
          <component :is="page" />
        </article>
        <RouterLink
          v-if="next"
          :to="`/help/${next.slug}`"
          class="mt-8 inline-flex items-center gap-1 text-sm font-medium text-primary"
          data-testid="help-next"
        >
          Next: {{ next.title }} <ArrowRight class="size-4" />
        </RouterLink>
      </template>

      <template v-else>
        <h2 class="text-xl font-semibold" data-testid="help-title">Help</h2>
        <p class="mt-1 mb-5 text-sm text-muted-foreground">What the app can do and how to use it. Ask a question, or pick a topic.</p>
        <HelpAsk class="max-w-prose" @same-page="showHash" />
        <ul class="grid gap-3 sm:grid-cols-2" data-testid="help-topics">
          <li v-for="t in HELP_TOPICS" :key="t.slug">
            <RouterLink :to="`/help/${t.slug}`" class="block h-full rounded-lg border p-4 transition-colors hover:bg-muted/50">
              <span class="block font-medium">{{ t.title }}</span>
              <span class="mt-1 block text-sm text-muted-foreground">{{ t.summary }}</span>
            </RouterLink>
          </li>
        </ul>
      </template>
    </section>
  </div>
</template>
