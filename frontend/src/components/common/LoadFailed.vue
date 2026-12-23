<script setup lang="ts">
import { RotateCw } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { browser } from "@/lib/browser";

// Not on its own: something may be typed elsewhere on the page.
</script>

<template>
  <div role="alert" class="flex flex-wrap items-center gap-x-3 gap-y-2 rounded-lg border border-dashed px-3 py-2.5 text-sm text-muted-foreground" data-testid="load-failed">
    <p class="min-w-0 flex-1 basis-56">This part couldn't be loaded. The app may have been updated, or the connection was lost.</p>
    <Button type="button" variant="outline" size="sm" @click="browser.reload()">
      <RotateCw class="size-3.5" aria-hidden="true" />
      Reload the page
    </Button>
  </div>
</template>
