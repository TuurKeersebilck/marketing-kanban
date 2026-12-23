<template>
  <!-- Between two ways to do the same. -->
  <div class="flex items-center gap-3 text-xs text-muted-foreground">
    <span class="h-px flex-1 bg-border" aria-hidden="true" />
    <slot />
    <span class="h-px flex-1 bg-border" aria-hidden="true" />
  </div>
</template>
