<script setup lang="ts">
import { computed } from "vue";
import { RouterLink, useRoute } from "vue-router";
import { Bot, Loader2, Undo2 } from "@lucide/vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { Button } from "@/components/ui/button";
import { actorName, byDay, describeLine, timeOfDay } from "@/lib/boardActivity";
import { deletionName } from "@/lib/deletions";
import { fullDateTime } from "@/lib/relativeTime";
import type { ActivityLine } from "@/services/activity";
import type { Deletion } from "@/services/deletions";

/** Everything that happened on the board (#232), under the day it did. */
const props = defineProps<{
  lines: ActivityLine[];
  prefix: string;
  /** Deletions with a restore running. */
  busy: Set<string>;
}>();
defineEmits<{ restore: [deletion: Deletion] }>();

const route = useRoute();
const days = computed(() =>
  byDay(props.lines).map((day) => ({ ...day, lines: day.lines.map((line) => ({ line, ...describeLine(line) })) })));
</script>

<template>
  <section v-for="day in days" :key="day.key" class="flex flex-col gap-2" :aria-label="day.title">
    <h3 class="font-display text-[1.0625rem] font-semibold tracking-tight">{{ day.title }}</h3>
    <ul class="list-card">
      <li v-for="{ line, text, was } in day.lines" :key="line.id" class="flex items-start gap-3 px-4 py-3 text-sm" data-testid="activity-line">
        <UserAvatar v-if="line.actor" :name="line.actor.displayName" :url="line.actor.avatarUrl" aria-hidden="true" />
        <span v-else class="flex size-6 shrink-0 items-center justify-center rounded-full bg-muted text-muted-foreground" aria-hidden="true">
          <Bot class="size-3.5" />
        </span>
        <div class="min-w-0 flex-1 pt-0.5">
          <p class="wrap-anywhere text-muted-foreground"><span class="font-medium text-foreground">{{ actorName(line) }}</span> {{ text }}</p>
          <p v-if="was" class="mt-0.5 text-xs wrap-anywhere text-muted-foreground">It was: {{ was }}</p>
          <p v-if="line.ticket" class="mt-0.5 truncate text-xs">
            <RouterLink
              v-if="!line.ticket.isDeleted"
              :to="{ name: 'board-activity', params: { prefix, ticketKey: line.ticket.key }, query: route.query }"
              class="rounded-sm text-foreground underline-offset-4 hover:underline"
              data-testid="activity-ticket-link"
            >
              <span class="mr-1.5 font-mono text-[11px] tracking-tight text-muted-foreground">{{ line.ticket.key }}</span>{{ line.ticket.title }}
            </RouterLink>
            <span v-else class="text-muted-foreground">
              <span class="mr-1.5 font-mono text-[11px] tracking-tight">{{ line.ticket.key }}</span>{{ line.ticket.title }}
            </span>
          </p>
        </div>
        <!-- On a phone the button goes under the time, so the text keeps its room. -->
        <div class="flex shrink-0 flex-col-reverse items-end gap-1.5 sm:flex-row sm:items-start sm:gap-3">
          <!-- A comment or file of a deleted ticket can't come back before the ticket does: Only deletions says so. -->
          <Button
            v-if="line.deletion && !line.deletion.ticketDeleted"
            variant="ghost"
            size="sm"
            class="-my-1 aria-disabled:opacity-50 max-sm:-mr-2.5"
            :aria-disabled="busy.has(line.deletion.id)"
            :data-deletion="line.deletion.id"
            :aria-label="`Restore ${deletionName(line.deletion)}`"
            data-testid="activity-restore"
            @click="$emit('restore', line.deletion)"
          >
            <Loader2 v-if="busy.has(line.deletion.id)" class="size-4 animate-spin" />
            <Undo2 v-else class="size-4" />
            Restore
          </Button>
          <time class="pt-0.5 text-xs text-muted-foreground tabular-nums" :datetime="line.createdAt" :title="fullDateTime(line.createdAt)">
            {{ timeOfDay(line.createdAt) }}
          </time>
        </div>
      </li>
    </ul>
  </section>
</template>
