<script setup lang="ts">
import { Skeleton } from "@/components/ui/skeleton";

withDefaults(defineProps<{ rows?: number; label?: string }>(), { rows: 3, label: "Loading" });
</script>

<template>
  <div class="space-y-3 p-6" role="status" aria-busy="true" :aria-label="label" data-testid="loading-state">
    <Skeleton v-for="i in rows" :key="i" class="h-10 w-full" />
  </div>
</template>
