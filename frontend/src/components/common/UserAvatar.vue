<script setup lang="ts">
import type { HTMLAttributes } from "vue";
import { cn } from "cn";
import { Avatar, AvatarFallback, AvatarImage } from "@/components/ui/avatar";
import { initials } from "@/lib/initials";
import { swatchClass } from "@/lib/swatch";

/**
 * A person's profile picture (#139), or their initials while it loads, when it fails and when they have none.
 * Decorative: callers say the name in text, so the image has an empty alt.
 */
const props = defineProps<{ name: string; url?: string | null; class?: HTMLAttributes["class"] }>();
</script>

<template>
  <Avatar :class="cn('size-6 text-[10px]', props.class)" data-testid="user-avatar">
    <AvatarImage v-if="url" :src="url" alt="" class="object-cover" data-testid="user-avatar-image" />
    <AvatarFallback :class="cn('font-semibold', swatchClass(name))">{{ initials(name) }}</AvatarFallback>
  </Avatar>
</template>
