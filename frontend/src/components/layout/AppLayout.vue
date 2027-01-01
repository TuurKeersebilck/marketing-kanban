<script setup lang="ts">
import { computed, ref } from "vue";
import { Search } from "@lucide/vue";
import { useRoute } from "vue-router";
import { useEventListener } from "@vueuse/core";
import { SidebarInset, SidebarProvider, SidebarTrigger } from "@/components/ui/sidebar";
import { Separator } from "@/components/ui/separator";
import AppSidebar from "./AppSidebar.vue";
import QuickJump from "./QuickJump.vue";
import NotificationBell from "./NotificationBell.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { pageTitleOverride } from "@/composables/usePageTitle";

const route = useRoute();
// The layout only renders for signed-in users, so this is the moment to load their boards.
const workspace = useWorkspaceStore();
void workspace.loadBoards();
// Back in this tab: someone may have been added to a board meanwhile (#219).
useEventListener(document, "visibilitychange", () => {
  if (document.visibilityState === "visible") void workspace.loadBoards();
});
const searching = ref(false);
const isMac = typeof navigator !== "undefined" && /Mac|iPhone|iPad/.test(navigator.platform || navigator.userAgent);
/**
 * Pages whose own header already names them in large type: the bar keeps the title for screen readers
 * only, so it isn't shown twice. Settings and help always draw that header. A board page draws it only
 * once the board has loaded, which is when it sets the title override; while it loads or when the board
 * isn't found, the bar shows the title.
 */
const BOARD_HEADER_ROUTES = new Set(["board", "board-backlog", "board-calendar", "board-archived", "board-recurring", "board-activity", "board-settings"]);
const titleInPage = computed(() => {
  const name = String(route.name);
  return name.startsWith("settings") || name === "help" || (BOARD_HEADER_ROUTES.has(name) && pageTitleOverride.value !== null);
});
const title = computed(() => pageTitleOverride.value ?? (route.meta.title as string | undefined) ?? "");
</script>

<template>
  <!-- Exactly the window height: pages scroll inside <main>, and a long board column inside itself (#123).
       The inset variant floats the content on the shell colour, as a panel with rounded corners. -->
  <SidebarProvider class="h-dvh">
    <AppSidebar />
    <SidebarInset class="min-w-0 overflow-hidden md:border md:border-sidebar-border">
      <header class="flex h-14 shrink-0 items-center gap-2 px-3 sm:px-4">
        <SidebarTrigger class="text-muted-foreground" />
        <Separator v-if="!titleInPage" orientation="vertical" class="mr-1 data-[orientation=vertical]:h-4" />
        <h1 :class="['truncate font-display text-[0.9375rem] font-semibold', titleInPage && 'sr-only']" data-testid="page-title">{{ title }}</h1>
        <button
          type="button"
          class="group/search ml-auto flex h-9 shrink-0 items-center gap-2 rounded-full border border-input bg-card px-3 text-sm text-muted-foreground shadow-card transition-colors hover:border-ring/60 hover:text-foreground sm:w-64"
          aria-label="Search tickets"
          data-testid="quick-jump-open"
          @click="searching = true"
        >
          <Search class="size-4" />
          <span class="hidden sm:inline">Search tickets</span>
          <kbd class="pointer-events-none ml-auto hidden rounded-md bg-muted px-1.5 py-0.5 font-mono text-[10px] font-medium sm:inline">
            {{ isMac ? "⌘" : "Ctrl" }} K
          </kbd>
        </button>
        <NotificationBell />
      </header>
      <QuickJump v-model:open="searching" />
      <main class="min-h-0 flex-1 overflow-auto">
        <RouterView />
      </main>
    </SidebarInset>
  </SidebarProvider>
</template>
