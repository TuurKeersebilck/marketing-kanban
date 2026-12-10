<script setup lang="ts">
import { CircleAlert } from "@lucide/vue";
import { Button } from "@/components/ui/button";

withDefaults(defineProps<{ title?: string; message: string; retryable?: boolean }>(), {
  title: "Something went wrong",
  retryable: true,
});

defineEmits<{ retry: [] }>();
</script>

<template>
  <div class="flex flex-col items-center justify-center gap-3 px-6 py-16 text-center" role="alert" data-testid="error-state">
    <div class="bg-destructive/10 text-destructive flex size-10 items-center justify-center rounded-full">
      <CircleAlert class="size-5" aria-hidden="true" />
    </div>
    <div class="space-y-1">
      <h2 class="text-sm font-medium">{{ title }}</h2>
      <p class="text-muted-foreground max-w-sm text-sm">{{ message }}</p>
    </div>
    <Button v-if="retryable" variant="outline" size="sm" @click="$emit('retry')">Try again</Button>
  </div>
</template>
