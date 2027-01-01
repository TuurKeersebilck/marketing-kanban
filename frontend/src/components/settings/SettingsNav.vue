<script setup lang="ts">
import { computed } from "vue";
import { useRoute, useRouter } from "vue-router";
import { useQuery } from "@tanstack/vue-query";
import { Select, SelectContent, SelectGroup, SelectItem, SelectLabel, SelectTrigger, SelectValue } from "@/components/ui/select";
import { queryClient } from "@/lib/queryClient";
import { feedbackCountQuery } from "@/services/feedback";
import { useAuthStore } from "@/stores/auth";
import type { WorkspacePermission } from "@/services/auth";

/**
 * The settings menu (#164): what is yours, then (for admins) what is the workspace's. A list on the left on
 * wide screens; one dropdown on a phone, so the page itself starts right below it.
 */
const auth = useAuthStore();
const route = useRoute();
const router = useRouter();

const FEEDBACK = "/settings/workspace/feedback";
/** Shown with any one of these permissions. */
type Item = { to: string; label: string; needs?: WorkspacePermission[] };
const GROUPS: { title: string; items: Item[] }[] = [
  {
    title: "Your account",
    items: [
      { to: "/settings/account", label: "Profile" },
      { to: "/settings/notifications", label: "Notifications" },
      { to: "/settings/calendar", label: "Calendar feed" },
      { to: "/settings/assistants", label: "AI assistants" },
    ],
  },
  {
    title: "Workspace",
    items: [
      { to: "/settings/workspace", label: "General", needs: ["WorkspaceManageSettings"] },
      { to: "/settings/users", label: "Users", needs: ["WorkspaceManageUsers"] },
      { to: "/settings/workspace/notifications", label: "Notifications", needs: ["WorkspaceManageSettings"] },
      // The switch needs the settings permission, the list of connections the users permission.
      { to: "/settings/workspace/assistants", label: "AI assistants", needs: ["WorkspaceManageSettings", "WorkspaceManageUsers"] },
      { to: FEEDBACK, label: "Feedback", needs: ["WorkspaceManageSettings"] },
    ],
  },
];
const groups = computed(() =>
  GROUPS.map((g) => ({ ...g, items: g.items.filter((i) => !i.needs || i.needs.some((p) => auth.can(p))) })).filter((g) => g.items.length),
);
/** Open reports (#198), next to their page in the menu. When it can't be read there is just no number. */
const { data: openFeedback } = useQuery({ ...feedbackCountQuery, enabled: () => auth.can("WorkspaceManageSettings") }, queryClient);
const countOf = (item: Item) => (item.to === FEEDBACK && openFeedback.value ? openFeedback.value : null);
const current = computed(() => groups.value.flatMap((g) => g.items).find((i) => i.to === route.path)?.to);
</script>

<template>
  <nav aria-label="Settings" data-testid="settings-nav">
    <!-- Phone: one dropdown. -->
    <Select :model-value="current" @update:model-value="(to) => to && router.push(String(to))">
      <SelectTrigger class="w-full md:hidden" aria-label="Settings page" data-testid="settings-nav-select"><SelectValue placeholder="Choose a page" /></SelectTrigger>
      <SelectContent>
        <SelectGroup v-for="g in groups" :key="g.title">
          <SelectLabel>{{ g.title }}</SelectLabel>
          <SelectItem v-for="i in g.items" :key="i.to" :value="i.to">{{ i.label }}<template v-if="countOf(i)"> ({{ countOf(i) }})</template></SelectItem>
        </SelectGroup>
      </SelectContent>
    </Select>
    <!-- Wide: the list. -->
    <div class="hidden flex-col gap-6 md:flex">
      <div v-for="g in groups" :key="g.title">
        <h3 class="px-3 pb-1.5 text-xs font-medium tracking-wide text-muted-foreground uppercase">{{ g.title }}</h3>
        <ul class="flex flex-col gap-0.5">
          <li v-for="i in g.items" :key="i.to">
            <RouterLink
              :to="i.to"
              class="relative flex h-9 items-center rounded-md px-3 text-sm text-muted-foreground transition-colors hover:bg-accent hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none"
              exact-active-class="!bg-accent font-semibold !text-foreground before:absolute before:inset-y-2 before:left-0 before:w-0.75 before:rounded-full before:bg-highlight"
              :data-testid="`settings-link-${i.to.replace('/settings/', '').replace('/', '-')}`"
            >
              {{ i.label }}
              <span v-if="countOf(i)" class="count-pill ml-auto" data-testid="feedback-count">{{ countOf(i) }}<span class="sr-only"> open</span></span>
            </RouterLink>
          </li>
        </ul>
      </div>
    </div>
  </nav>
</template>
