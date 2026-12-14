<script setup lang="ts">
import type { HTMLAttributes } from "vue"
import { cn } from "cn"

interface SkeletonProps {
  class?: HTMLAttributes["class"]
}

const props = defineProps<SkeletonProps>()
</script>

<template>
  <div
    data-slot="skeleton"
    :class="cn('animate-pulse rounded-md bg-foreground/[0.06] motion-reduce:animate-none dark:bg-white/[0.06]', props.class)"
  />
</template>
