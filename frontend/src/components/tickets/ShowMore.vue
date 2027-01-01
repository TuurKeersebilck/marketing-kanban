<script setup lang="ts">
/** The end of the drawn part of a long list (`useGrowingList`). Scrolling adds the rest before this comes into view. */
defineProps<{ hidden: number }>();
</script>

<template>
  <button
    type="button"
    class="mt-1.5 w-full shrink-0 rounded-lg py-2 text-center text-xs text-muted-foreground hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/80 focus-visible:outline-none"
    data-testid="show-more"
  >
    Show more ({{ hidden }} not shown)
  </button>
</template>
