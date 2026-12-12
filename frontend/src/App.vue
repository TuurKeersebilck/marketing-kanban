<script setup lang="ts">
import { Toaster } from "@/components/ui/sonner";
import { TooltipProvider } from "reka-ui";
import { computed } from "vue";
import { useMediaQuery } from "@vueuse/core";
import { useTheme } from "@/composables/useTheme";
import { useWorkspaceStore } from "@/stores/workspace";

const { isDark } = useTheme();
// Name and logo show everywhere, the login page included.
void useWorkspaceStore().loadInfo();
// Toasts sit bottom left, away from the ticket panel's footer (Archive, Restore, Delete) bottom right.
// Below 900px the panel (512px, full width on a phone) reaches under them, so there they sit above the
// footer instead of on it. Under 600px sonner uses mobileOffset.
const narrow = useMediaQuery("(max-width: 899px)");
const offset = computed(() => ({ bottom: narrow.value ? 84 : 24 }));
const mobileOffset = { bottom: 84 };
</script>

<template>
  <!-- The only TooltipProvider: one delay for the whole app (see SidebarProvider). -->
  <TooltipProvider :delay-duration="200">
    <RouterView />
  </TooltipProvider>
  <!-- pointer-events-auto: an open panel or dialog turns pointer events off outside itself, which would
       make a toast's Undo and close buttons unclickable while the ticket panel is open. -->
  <Toaster :theme="isDark ? 'dark' : 'light'" position="bottom-left" :offset="offset" :mobile-offset="mobileOffset" rich-colors close-button class="pointer-events-auto" />
</template>
