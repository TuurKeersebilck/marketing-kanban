<script setup lang="ts">
import { Skeleton } from "@/components/ui/skeleton";

/** The board's shape while it loads: the header, then lanes with a few cards, so nothing jumps when it arrives. */
const cards = [3, 2, 2, 1];
</script>

<template>
  <div class="flex h-full flex-col" role="status" aria-busy="true" aria-label="Loading board" data-testid="loading-state">
    <div class="flex items-center gap-3 px-4 pt-3 sm:px-6 sm:pt-4">
      <Skeleton class="size-8 rounded-[0.625rem] sm:size-9" />
      <Skeleton class="h-6 w-44" />
    </div>
    <div class="flex gap-5 px-4 pt-4 pb-3 sm:px-6">
      <Skeleton v-for="w in [12, 16, 16, 18]" :key="w" class="h-4" :style="{ width: `${w * 4}px` }" />
    </div>
    <div class="flex min-h-0 flex-1 gap-3 overflow-hidden p-4 sm:px-6">
      <div v-for="(n, i) in cards" :key="i" class="flex w-72 shrink-0 flex-col gap-2 rounded-2xl bg-lane p-2 max-sm:w-[calc(100vw-3.5rem)]">
        <Skeleton class="mx-1.5 my-2 h-4 w-24" />
        <div v-for="c in n" :key="c" class="flex flex-col gap-2.5 rounded-xl bg-card p-3 shadow-card">
          <Skeleton class="h-3 w-16" />
          <Skeleton class="h-4 w-11/12" />
          <Skeleton class="h-3 w-20" />
        </div>
      </div>
    </div>
  </div>
</template>
