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
  <Toaster :theme="isDark ? 'dark' : 'light'" position="bottom-right" rich-colors close-button />
</template>
