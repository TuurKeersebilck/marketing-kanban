<script setup lang="ts">
import { computed } from "vue";
import { storeToRefs } from "pinia";
import LegalLinks from "@/components/common/LegalLinks.vue";
import StatusGlyph from "@/components/common/StatusGlyph.vue";
import { useWorkspaceStore } from "@/stores/workspace";
import { swatchClass } from "@/lib/swatch";

defineProps<{ title: string; subtitle?: string }>();
const { name, logoUrl } = storeToRefs(useWorkspaceStore());

const initials = computed(() =>
  name.value
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((word) => word[0]?.toUpperCase() ?? "")
    .join(""),
);
// The name is the poster on wide screens: long names step down a size so they stay on two or three lines.
const nameSize = computed(() =>
  name.value.length > 32 ? "text-5xl" : name.value.length > 20 ? "text-6xl" : "text-7xl",
);
</script>

<template>
  <!--
    The signed-out pages (login, invite, password reset). Wide screens: a brand panel about this workspace
    (each company runs its own instance) next to the form. Phones: the form under a compact brand header.
    The panel's board is made of the app's own parts (status glyphs, cards, a highlighter mark) and is
    decorative only.
  -->
  <main class="grid min-h-svh bg-background lg:grid-cols-[minmax(0,1.1fr)_minmax(0,1fr)]">
    <aside
      class="auth-panel relative hidden overflow-hidden bg-primary p-12 text-primary-foreground lg:flex lg:flex-col dark:bg-shell dark:text-foreground"
      data-testid="auth-brand"
    >
      <div class="flex items-center gap-3">
        <img v-if="logoUrl" :src="logoUrl" :alt="`${name} logo`" class="size-11 rounded-xl bg-white object-contain p-1" />
        <span
          v-else
          class="flex size-11 items-center justify-center rounded-xl bg-highlight font-display text-base font-bold tracking-tight text-highlight-foreground"
          aria-hidden="true"
        >{{ initials }}</span>
        <span class="font-mono text-[11px] tracking-[0.18em] uppercase opacity-60" aria-hidden="true">Workspace</span>
      </div>

      <!-- A small board in motion: three lanes, one card lifted on its way to done. -->
      <div class="relative my-auto grid w-full max-w-xl grid-cols-3 xl:max-w-2xl gap-3 py-12" aria-hidden="true">
        <div v-for="(lane, i) in (['Unstarted', 'Started', 'Done'] as const)" :key="lane" class="flex flex-col gap-2.5 rounded-2xl bg-white/[0.045] p-2.5">
          <div class="flex items-center gap-2 px-1 pt-0.5">
            <StatusGlyph :category="lane" class="size-3.5" />
            <span class="h-1.5 rounded-full bg-current opacity-25" :class="['w-14', 'w-10', 'w-8'][i]" />
            <span class="ml-auto font-mono text-[10px] opacity-40">{{ [3, 2, 4][i] }}</span>
          </div>
          <div class="auth-card rounded-xl bg-white/[0.07] p-3">
            <span class="block h-1.5 w-4/5 rounded-full bg-current opacity-50" />
            <span class="mt-2 block h-1.5 w-1/2 rounded-full bg-current opacity-25" />
            <div class="mt-4 flex items-center gap-1.5">
              <span class="h-3.5 w-9 rounded-full" :class="i === 0 ? 'bg-highlight' : 'bg-white/10'" />
              <span class="ml-auto size-4 rounded-full" :class="swatchClass(['AP', 'LV', 'JM'][i]!)" />
            </div>
          </div>
          <div v-if="i !== 1" class="rounded-xl bg-white/[0.07] p-3">
            <span class="block h-1.5 w-3/5 rounded-full bg-current opacity-50" />
            <div class="mt-4 flex items-center gap-1.5">
              <span class="h-3.5 w-7 rounded-full bg-white/10" />
              <span class="ml-auto size-4 rounded-full" :class="swatchClass(['SD', 'AN', 'BK'][i]!)" />
            </div>
          </div>
          <!-- The lifted card, mid-drag (the board's own drag look: tilted, with a deep shadow). -->
          <div v-if="i === 1" class="relative h-[4.75rem] rounded-xl border border-dashed border-white/15">
            <div class="auth-lifted absolute -top-1 left-5 w-[calc(100%+1rem)] rounded-xl bg-card p-3 text-card-foreground shadow-lift dark:bg-[oklch(0.3_0.012_265)] dark:ring-1 dark:ring-white/10">
              <div class="flex items-center gap-2">
                <StatusGlyph category="Started" class="size-3" />
                <span class="h-1.5 w-3/5 rounded-full bg-current opacity-70" />
              </div>
              <span class="mt-2 block h-1.5 w-2/5 rounded-full bg-current opacity-25" />
              <div class="mt-3 flex items-center gap-1.5">
                <span class="h-3.5 w-10 rounded-full bg-highlight" />
                <span class="ml-auto size-4 rounded-full" :class="swatchClass('NM')" />
              </div>
            </div>
          </div>
          <div v-else-if="i === 2" class="rounded-xl bg-white/[0.07] p-3 opacity-60">
            <span class="block h-1.5 w-2/3 rounded-full bg-current opacity-50" />
          </div>
        </div>
      </div>

      <div class="max-w-xl">
        <p
          class="font-display font-semibold leading-[0.95] tracking-[-0.03em] text-balance break-words"
          :class="nameSize"
          data-testid="auth-workspace-name"
        >
          {{ name }}
        </p>
        <!-- The highlighter stroke under the name. -->
        <svg viewBox="0 0 320 20" class="mt-4 h-5 w-56 text-highlight" fill="none" aria-hidden="true">
          <path d="M5 13 C 70 6, 170 4, 315 9" stroke="currentColor" stroke-width="10" stroke-linecap="round" opacity="0.92" />
        </svg>
      </div>
    </aside>

    <div class="flex flex-col">
      <!-- Phones and tablets: the workspace in a compact ink band above the form. -->
      <header
        class="auth-panel relative overflow-hidden bg-primary px-5 pt-6 pb-5 text-primary-foreground sm:px-10 lg:hidden dark:bg-shell dark:text-foreground"
        data-testid="auth-brand-compact"
      >
        <div class="flex items-center gap-3">
          <img v-if="logoUrl" :src="logoUrl" :alt="`${name} logo`" class="size-10 shrink-0 rounded-xl bg-white object-contain p-0.5" />
          <span
            v-else
            class="flex size-10 shrink-0 items-center justify-center rounded-xl bg-highlight font-display text-sm font-bold tracking-tight text-highlight-foreground"
            aria-hidden="true"
          >{{ initials }}</span>
          <span class="ml-auto flex items-center gap-1.5" aria-hidden="true">
            <StatusGlyph category="Unstarted" class="size-3.5" />
            <StatusGlyph category="Started" class="size-3.5" />
            <StatusGlyph category="Done" class="size-3.5" />
          </span>
        </div>
        <p class="mt-6 font-display text-3xl leading-none font-semibold tracking-[-0.025em] text-balance break-words">{{ name }}</p>
        <svg viewBox="0 0 320 20" class="mt-2.5 h-3.5 w-36 text-highlight" fill="none" aria-hidden="true">
          <path d="M5 13 C 70 6, 170 4, 315 9" stroke="currentColor" stroke-width="10" stroke-linecap="round" opacity="0.92" />
        </svg>
      </header>

      <div class="flex flex-1 flex-col px-5 pt-8 pb-10 sm:px-10 lg:justify-center lg:py-12">
        <div class="mx-auto w-full max-w-sm sm:my-auto lg:my-0">
          <div class="mb-8">
            <h1 class="text-3xl font-semibold tracking-tight">{{ title }}</h1>
            <p v-if="subtitle" class="mt-2 text-sm text-muted-foreground">
              {{ subtitle }}
            </p>
          </div>
          <slot />
          <LegalLinks class="mt-8" />
        </div>
      </div>
    </div>
  </main>
</template>

<style scoped>
/* A faint dot grid on the brand panel, like a studio cutting mat. */
.auth-panel {
  background-image: radial-gradient(circle at 1px 1px, rgb(255 255 255 / 0.07) 1px, transparent 0);
  background-size: 22px 22px;
}
.auth-lifted {
  rotate: 3deg;
  animation: auth-float 6s ease-in-out infinite;
}
@keyframes auth-float {
  0%, 100% { translate: 0 0; }
  50% { translate: 4px -5px; }
}
@media (prefers-reduced-motion: reduce) {
  .auth-lifted { animation: none; }
}
</style>
