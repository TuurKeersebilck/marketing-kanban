<script setup lang="ts">
import { computed, ref } from "vue";
import { useRoute } from "vue-router";
import { useQuery } from "@tanstack/vue-query";
import { Bug, ChevronRight, CircleCheck, Lightbulb, MessageSquareText } from "@lucide/vue";
import EmptyState from "@/components/common/EmptyState.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import FeedbackDialog from "@/components/settings/FeedbackDialog.vue";
import SettingsLayout from "@/components/settings/SettingsLayout.vue";
import { Skeleton } from "@/components/ui/skeleton";
import { toApiError } from "@/lib/apiError";
import { FEEDBACK_TYPES } from "@/lib/feedback";
import { queryClient } from "@/lib/queryClient";
import { fullDateTime, relativeTime } from "@/lib/relativeTime";
import { FEEDBACK_KEY, feedbackListQuery, type FeedbackRow } from "@/services/feedback";

/** Settings → Workspace → Feedback (#198): what people reported through their AI assistant, for admins to check now and then. */
const route = useRoute();
const done = computed(() => route.query.tab === "done");
const query = useQuery(computed(() => feedbackListQuery(done.value)), queryClient);
const list = computed(() => query.data.value);
const failed = computed(() => (query.error.value ? toApiError(query.error.value).message : null));
const tabs = computed(() => [
  { id: "open", label: "Open", active: !done.value, query: {} },
  { id: "done", label: "Done", active: done.value, query: { tab: "done" } },
]);

const dialogOpen = ref(false);
const opened = ref<FeedbackRow | null>(null);
function show(row: FeedbackRow) {
  opened.value = row;
  dialogOpen.value = true;
}
const refresh = () => void queryClient.invalidateQueries({ queryKey: FEEDBACK_KEY });
</script>

<template>
  <SettingsLayout>
    <section class="flex min-w-0 flex-col gap-5" data-testid="feedback">
      <div class="flex flex-col gap-1">
        <h3 class="font-display text-[1.0625rem] font-semibold tracking-tight">Feedback</h3>
        <p class="max-w-2xl text-sm text-pretty text-muted-foreground">
          Problems with the app and wishes for it, as people report them through their AI assistant. Only Workspace Admins see this page.
        </p>
      </div>

      <nav class="flex gap-5 shadow-[inset_0_-1px_0_var(--color-border)]" aria-label="Reports">
        <RouterLink
          v-for="t in tabs"
          :key="t.id"
          :to="{ path: route.path, query: t.query }"
          :class="[
            'relative flex h-10 items-center gap-1.5 text-sm transition-colors focus-visible:outline-none focus-visible:after:bg-ring',
            'after:absolute after:inset-x-0 after:bottom-0 after:h-0.75 after:rounded-t-full after:transition-colors',
            t.active ? 'font-semibold text-foreground after:bg-highlight' : 'font-medium text-muted-foreground hover:text-foreground hover:after:bg-border',
          ]"
          :aria-current="t.active ? 'page' : undefined"
          :data-testid="`feedback-tab-${t.id}`"
        >
          {{ t.label }}
          <span v-if="t.id === 'open' && list" class="count-pill">{{ list.open }}</span>
        </RouterLink>
      </nav>

      <ErrorState v-if="failed && !list" :message="failed" @retry="query.refetch()" />
      <div v-else-if="!list" class="list-card" aria-busy="true">
        <div v-for="i in 3" :key="i" class="flex flex-col gap-2 px-4 py-3.5 sm:px-5">
          <Skeleton class="h-4 w-2/3" />
          <Skeleton class="h-3 w-40" />
        </div>
      </div>
      <EmptyState
        v-else-if="!list.reports.length && done"
        :icon="CircleCheck"
        title="Nothing done yet"
        description="Reports you mark as done go here, so you can look them up later."
      />
      <EmptyState
        v-else-if="!list.reports.length"
        :icon="MessageSquareText"
        title="No open reports"
        description="Anyone who connected an AI assistant can tell it what goes wrong in the app or what they miss. It asks what is needed to make that clear, and sends it here."
      >
        <RouterLink to="/settings/workspace/assistants" class="text-sm font-medium underline underline-offset-4">Who has an assistant connected</RouterLink>
      </EmptyState>
      <template v-else>
        <ul class="list-card">
          <li v-for="row in list.reports" :key="row.id">
            <button
              type="button"
              class="group flex w-full items-start gap-3 px-4 py-3 text-left transition-colors hover:bg-accent/50 focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none focus-visible:ring-inset sm:px-5"
              data-testid="feedback-row"
              @click="show(row)"
            >
              <component :is="row.type === 'Problem' ? Bug : Lightbulb" class="mt-0.5 size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
              <span class="min-w-0 flex-1">
                <span class="block text-sm font-medium wrap-anywhere">{{ row.summary }}</span>
                <span class="mt-0.5 block text-xs text-muted-foreground">
                  {{ FEEDBACK_TYPES[row.type] }} · {{ row.reporter }} · <time :datetime="row.createdAt" :title="fullDateTime(row.createdAt)">{{ relativeTime(row.createdAt) }}</time>
                </span>
              </span>
              <ChevronRight class="mt-0.5 size-4 shrink-0 text-muted-foreground transition-transform group-hover:translate-x-0.5" aria-hidden="true" />
            </button>
          </li>
        </ul>
        <p v-if="list.total > list.reports.length" class="text-xs text-muted-foreground">The newest {{ list.reports.length }} of {{ list.total }}.</p>
      </template>
    </section>
    <FeedbackDialog v-model:open="dialogOpen" :row="opened" @changed="refresh" />
  </SettingsLayout>
</template>
