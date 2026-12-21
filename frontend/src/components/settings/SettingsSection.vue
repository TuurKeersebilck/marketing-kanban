<script setup lang="ts">
/**
 * One group of settings: on wide screens the heading and a short description on the left and the
 * controls in a panel on the right; stacked on phones. `flush` drops the panel's padding for lists
 * whose rows run edge to edge. `tone="danger"` marks an irreversible-feeling action (archive).
 * Attributes (data-testid) land on the <section>. The heading is an h3: the page title is the h2.
 */
withDefaults(defineProps<{ title: string; description?: string; flush?: boolean; tone?: "default" | "danger" }>(), {
  description: undefined,
  flush: false,
  tone: "default",
});
</script>

<template>
  <!-- Beside each other from a wide enough column: the board's settings page or a settings page next to its menu. -->
  <section class="grid gap-x-10 gap-y-4 py-8 first:pt-2 last:pb-2 @3xl:grid-cols-[minmax(0,15rem)_minmax(0,1fr)]">
    <div class="min-w-0 @3xl:pt-1">
      <h3 class="font-display text-[1.0625rem] font-semibold tracking-tight" :class="tone === 'danger' ? 'text-destructive' : ''">{{ title }}</h3>
      <p v-if="description || $slots.description" class="mt-1.5 text-sm leading-relaxed text-muted-foreground text-pretty">
        <slot name="description">{{ description }}</slot>
      </p>
      <slot name="aside" />
    </div>
    <div
      class="min-w-0 self-start rounded-xl border bg-card shadow-card"
      :class="[flush ? 'overflow-hidden' : 'p-5 sm:p-6', tone === 'danger' ? 'border-destructive/25' : '']"
    >
      <slot />
    </div>
  </section>
</template>
