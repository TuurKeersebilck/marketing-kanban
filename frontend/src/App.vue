<script setup lang="ts">
import { Toaster } from "@/components/ui/sonner";
import { TooltipProvider } from "reka-ui";
import { useTheme } from "@/composables/useTheme";

const { isDark } = useTheme();
</script>

<template>
  <TooltipProvider :delay-duration="300">
    <RouterView />
  </TooltipProvider>
  <Toaster :theme="isDark ? 'dark' : 'light'" position="bottom-right" rich-colors close-button />
</template>
