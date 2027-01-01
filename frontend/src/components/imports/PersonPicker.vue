<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Check, ChevronsUpDown } from "@lucide/vue";
import { refDebounced } from "@vueuse/core";
import { useQuery } from "@tanstack/vue-query";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { Button } from "@/components/ui/button";
import {
  Combobox, ComboboxAnchor, ComboboxEmpty, ComboboxInput, ComboboxItem, ComboboxItemIndicator, ComboboxList, ComboboxTrigger, ComboboxViewport,
} from "@/components/ui/combobox";
import { lookupUsers, type UserLookup } from "@/services/users";

/** Someone with an account here, or nobody. The server searches: it gives 20 at most, and only people the caller may see. */
const model = defineModel<UserLookup | null>({ required: true });
defineProps<{ label: string; disabled?: boolean }>();

const NOBODY = "nobody";
const open = ref(false);
const search = ref("");
const term = refDebounced(search, 200);
watch(open, () => (search.value = ""));
const { data, isFetching, isError } = useQuery({
  queryKey: computed(() => ["users", "lookup", term.value.trim()]),
  queryFn: () => lookupUsers(term.value.trim()),
  enabled: open,
  staleTime: 30_000,
  placeholderData: (before) => before, // the list doesn't blink with every letter
});
const people = computed(() => data.value ?? []);

function choose(value: unknown) {
  model.value = people.value.find((p) => p.id === value) ?? (model.value?.id === value ? model.value : null);
}
</script>

<template>
  <Combobox v-model:open="open" :model-value="model?.id ?? NOBODY" :ignore-filter="true" :disabled="disabled" @update:model-value="choose">
    <ComboboxAnchor as-child class="w-full">
      <ComboboxTrigger as-child>
        <Button type="button" variant="outline" class="w-full justify-between font-normal" :aria-label="`${label}: ${model?.displayName ?? 'nobody'}`">
          <span v-if="model" class="flex min-w-0 items-center gap-2"><UserAvatar :name="model.displayName" class="size-5" /><span class="truncate">{{ model.displayName }}</span></span>
          <span v-else class="text-muted-foreground">Nobody</span>
          <ChevronsUpDown class="size-4 opacity-50" />
        </Button>
      </ComboboxTrigger>
    </ComboboxAnchor>
    <ComboboxList class="w-(--reka-combobox-trigger-width) min-w-64" align="start">
      <!-- Without display-value it starts with the chosen value, an id, and searches for that. -->
      <ComboboxInput v-model="search" :display-value="() => ''" placeholder="Name or email" data-testid="person-search" />
      <ComboboxEmpty v-if="isFetching || !isError" class="py-6 text-center text-sm text-muted-foreground">
        {{ isFetching ? "Searching..." : "Nobody found." }}
      </ComboboxEmpty>
      <p v-if="isError && !isFetching" role="alert" class="px-3 py-2 text-sm text-destructive" data-testid="person-error">The people couldn't be loaded. Try again.</p>
      <ComboboxViewport class="max-h-64 p-1">
        <ComboboxItem v-if="!search.trim()" :value="NOBODY" data-testid="person-nobody">
          Nobody
          <ComboboxItemIndicator class="ml-auto"><Check class="size-4" /></ComboboxItemIndicator>
        </ComboboxItem>
        <ComboboxItem v-for="person in people" :key="person.id" :value="person.id" :data-testid="`person-${person.id}`">
          <UserAvatar :name="person.displayName" />
          <span class="min-w-0"><span class="block truncate">{{ person.displayName }}</span><span class="block truncate text-xs text-muted-foreground">{{ person.email }}</span></span>
          <ComboboxItemIndicator class="ml-auto"><Check class="size-4" /></ComboboxItemIndicator>
        </ComboboxItem>
      </ComboboxViewport>
    </ComboboxList>
  </Combobox>
</template>
