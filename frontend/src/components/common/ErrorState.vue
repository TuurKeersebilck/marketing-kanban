<script setup lang="ts">
import { Button } from "@/components/ui/button";

withDefaults(defineProps<{ title?: string; message: string; retryable?: boolean }>(), {
  title: "Something went wrong",
  retryable: true,
});

defineEmits<{ retry: [] }>();
</script>

<template>
  <div class="flex flex-1 flex-col items-center justify-center gap-4 px-6 py-16 text-center" role="alert" data-testid="error-state">
    <!-- The status-ring language, broken: a ring with a gap and an exclamation mark, in the error colour. -->
    <svg viewBox="0 0 48 48" class="mb-1 size-12 text-destructive" aria-hidden="true">
      <circle cx="24" cy="24" r="22" fill="currentColor" fill-opacity="0.1" />
      <path d="M24 9a15 15 0 1 1-13 7.5" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" />
      <path d="M24 17v9" stroke="currentColor" stroke-width="2.75" stroke-linecap="round" />
      <circle cx="24" cy="32" r="1.75" fill="currentColor" />
    </svg>
    <div class="space-y-1.5">
      <h2 class="text-xl font-semibold tracking-tight text-balance">{{ title }}</h2>
      <p class="max-w-sm text-sm text-pretty text-muted-foreground">{{ message }}</p>
    </div>
    <Button v-if="retryable" variant="outline" size="sm" @click="$emit('retry')">Try again</Button>
  </div>
</template>
