<script setup lang="ts">
import { computed } from "vue";
import { useRoute } from "vue-router";
import { SidebarInset, SidebarProvider, SidebarTrigger } from "@/components/ui/sidebar";
import { Separator } from "@/components/ui/separator";
import AppSidebar from "./AppSidebar.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { pageTitleOverride } from "@/composables/usePageTitle";

const route = useRoute();
// The layout only renders for signed-in users, so this is the moment to load their boards.
void useWorkspaceStore().loadBoards();
const title = computed(() => pageTitleOverride.value ?? (route.meta.title as string | undefined) ?? "");
</script>

<template>
  <SidebarProvider>
    <AppSidebar />
    <SidebarInset class="min-w-0">
      <header class="flex h-12 shrink-0 items-center gap-2 border-b px-3">
        <SidebarTrigger />
        <Separator orientation="vertical" class="mr-1 data-[orientation=vertical]:h-4" />
        <h1 class="truncate text-sm font-medium" data-testid="page-title">{{ title }}</h1>
      </header>
      <main class="min-h-0 flex-1 overflow-auto">
        <RouterView />
      </main>
    </SidebarInset>
  </SidebarProvider>
</template>
