<script setup lang="ts">
import { computed, ref } from "vue";
import { Search } from "@lucide/vue";
import { useRoute } from "vue-router";
import { SidebarInset, SidebarProvider, SidebarTrigger } from "@/components/ui/sidebar";
import { Separator } from "@/components/ui/separator";
import AppSidebar from "./AppSidebar.vue";
import QuickJump from "./QuickJump.vue";
import NotificationBell from "./NotificationBell.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { pageTitleOverride } from "@/composables/usePageTitle";

const route = useRoute();
// The layout only renders for signed-in users, so this is the moment to load their boards.
void useWorkspaceStore().loadBoards();
const searching = ref(false);
const isMac = typeof navigator !== "undefined" && /Mac|iPhone|iPad/.test(navigator.platform || navigator.userAgent);
const title = computed(() => pageTitleOverride.value ?? (route.meta.title as string | undefined) ?? "");
</script>

<template>
  <!-- Exactly the window height: pages scroll inside <main>, and a long board column inside itself (#123). -->
  <SidebarProvider class="h-dvh">
    <AppSidebar />
    <SidebarInset class="min-w-0">
      <header class="flex h-12 shrink-0 items-center gap-2 border-b px-3">
        <SidebarTrigger />
        <Separator orientation="vertical" class="mr-1 data-[orientation=vertical]:h-4" />
        <h1 class="truncate text-sm font-medium" data-testid="page-title">{{ title }}</h1>
        <button
          type="button"
          class="ml-auto flex h-8 shrink-0 items-center gap-2 rounded-md border bg-background px-2.5 text-sm text-muted-foreground shadow-xs transition-colors hover:bg-accent hover:text-accent-foreground sm:w-56"
          aria-label="Search tickets"
          data-testid="quick-jump-open"
          @click="searching = true"
        >
          <Search class="size-4" />
          <span class="hidden sm:inline">Search tickets</span>
          <kbd class="pointer-events-none ml-auto hidden rounded border bg-muted px-1.5 font-mono text-[10px] sm:inline">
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
