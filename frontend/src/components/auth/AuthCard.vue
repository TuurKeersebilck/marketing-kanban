<script setup lang="ts">
import { storeToRefs } from "pinia";
import WorkspaceLogo from "@/components/layout/WorkspaceLogo.vue";
import { useWorkspaceStore } from "@/stores/workspace";

defineProps<{ title: string; subtitle?: string }>();
const { name, logoUrl } = storeToRefs(useWorkspaceStore());
</script>

<template>
  <!-- The centred card shared by the signed-out pages (login, invite, password reset). -->
  <main class="flex min-h-svh items-center justify-center bg-muted/40 p-4">
    <div class="w-full max-w-sm rounded-xl border bg-card p-6 shadow-sm sm:p-8">
      <div class="mb-6 flex flex-col items-center gap-3 text-center">
        <WorkspaceLogo :name="name" :logo-url="logoUrl" class="size-10" />
        <div>
          <h1 class="text-xl font-semibold tracking-tight">{{ title }}</h1>
          <p v-if="subtitle" class="text-sm text-muted-foreground">
            {{ subtitle }}
          </p>
        </div>
      </div>
      <slot />
    </div>
  </main>
</template>
