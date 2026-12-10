<script setup lang="ts">
import { Toaster } from "@/components/ui/sonner";
import { TooltipProvider } from "reka-ui";
import { useTheme } from "@/composables/useTheme";

const { isDark } = useTheme();
</script>

<template>
  <!-- The only TooltipProvider: one delay for the whole app (see SidebarProvider). -->
  <TooltipProvider :delay-duration="200">
    <RouterView />
  </TooltipProvider>
  <Toaster :theme="isDark ? 'dark' : 'light'" position="bottom-right" rich-colors close-button />
</template>
