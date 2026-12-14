<script setup lang="ts">
import { Button } from "@/components/ui/button";
</script>

<template>
  <div class="flex flex-col items-center justify-center gap-5 px-6 py-20 text-center" data-testid="empty-state">
    <!-- 404 with the zero drawn as a backlog ring (dashed: not there yet), on a highlighter stroke. -->
    <div class="relative flex items-center gap-1 font-display text-7xl leading-none font-bold tracking-tight sm:text-8xl" aria-hidden="true">
      <span class="absolute inset-x-[-0.15em] top-[55%] h-[0.32em] -rotate-2 rounded-sm bg-highlight/80 dark:bg-highlight/25" />
      <span class="relative">4</span>
      <svg viewBox="0 0 16 16" class="relative size-[0.78em] text-status-unstarted">
        <circle cx="8" cy="8" r="6.2" fill="none" stroke="currentColor" stroke-width="1.4" stroke-dasharray="2.2 2" />
      </svg>
      <span class="relative">4</span>
    </div>
    <div class="space-y-1.5">
      <h2 class="text-xl font-semibold tracking-tight">Page not found</h2>
      <p class="max-w-sm text-sm text-pretty text-muted-foreground">This page doesn't exist or you don't have access to it.</p>
    </div>
    <Button as-child variant="outline" size="sm"><RouterLink to="/">Go to home</RouterLink></Button>
  </div>
</template>
