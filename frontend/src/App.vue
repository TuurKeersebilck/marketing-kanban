<script setup lang="ts">
import { Toaster } from "@/components/ui/sonner";
import { TooltipProvider } from "reka-ui";
import { useTheme } from "@/composables/useTheme";
import { useWorkspaceStore } from "@/stores/workspace";

const { isDark } = useTheme();
// Name and logo show everywhere, the login page included.
void useWorkspaceStore().loadInfo();
</script>

<template>
  <!-- The only TooltipProvider: one delay for the whole app (see SidebarProvider). -->
  <TooltipProvider :delay-duration="200">
    <RouterView />
  </TooltipProvider>
  <!-- pointer-events-auto: an open panel or dialog turns pointer events off outside itself, which would
       make a toast's Undo and close buttons unclickable while the ticket panel is open. While it is open,
       style.css lifts the toasts above its footer (Archive, Restore, Delete). -->
  <Toaster :theme="isDark ? 'dark' : 'light'" position="bottom-right" rich-colors close-button class="pointer-events-auto" />
</template>
