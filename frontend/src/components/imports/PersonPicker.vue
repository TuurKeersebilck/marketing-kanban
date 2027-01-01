<script setup lang="ts">
import { computed, defineComponent, ref, watch } from "vue";
import { Check, ChevronsUpDown } from "@lucide/vue";
import { refDebounced } from "@vueuse/core";
import { useQuery } from "@tanstack/vue-query";
import { injectListboxRootContext } from "reka-ui";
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
const { data, isFetching, isError, isPlaceholderData } = useQuery({
  queryKey: computed(() => ["users", "lookup", term.value.trim()]),
  queryFn: () => lookupUsers(term.value.trim()),
  enabled: open,
  staleTime: 30_000,
  placeholderData: (before) => before, // the list doesn't blink with every letter
});
/** Who can be chosen; null is nobody. Without a search who is chosen comes first, so Enter right after opening changes nothing. */
const options = computed<(UserLookup | null)[]>(() => {
  const found = data.value ?? [];
  if (search.value.trim()) return found;
  const chosen = model.value;
  return chosen ? [chosen, null, ...found.filter((p) => p.id !== chosen.id)] : [null, ...found];
});
/** The list still shows what was found before the last letters. */
const behind = computed(() => search.value.trim() !== term.value.trim() || isPlaceholderData.value);

/**
 * The list marks its first row while you type, but then the answer isn't there yet, and that row can be gone with it.
 * A component, because only one inside the list can reach it (like in QuickJump).
 */
const MarkFirst = defineComponent(() => {
  const list = injectListboxRootContext();
  watch(options, () => list.highlightFirstItem(), { flush: "post" });
  return () => null;
});

function choose(value: unknown) {
  model.value = options.value.find((p) => p?.id === value) ?? null;
}
/** Someone you choose becomes a member and gets an email: Enter never takes one you weren't looking for. */
function onEnter(event: KeyboardEvent) {
  if (!behind.value) return;
  event.preventDefault();
  event.stopPropagation();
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
      <ComboboxInput v-model="search" :display-value="() => ''" placeholder="Name or email" data-testid="person-search" @keydown.enter.capture="onEnter" />
      <ComboboxEmpty v-if="isFetching || !isError" class="py-6 text-center text-sm text-muted-foreground">
        {{ isFetching ? "Searching..." : "Nobody found." }}
      </ComboboxEmpty>
      <p v-if="isError && !isFetching" role="alert" class="px-3 py-2 text-sm text-destructive" data-testid="person-error">The people couldn't be loaded. Try again.</p>
      <ComboboxViewport class="max-h-64 p-1">
        <MarkFirst />
        <ComboboxItem v-for="person in options" :key="person?.id ?? NOBODY" :value="person?.id ?? NOBODY" :data-testid="`person-${person?.id ?? NOBODY}`">
          <template v-if="person">
            <UserAvatar :name="person.displayName" />
            <span class="min-w-0"><span class="block truncate">{{ person.displayName }}</span><span class="block truncate text-xs text-muted-foreground">{{ person.email }}</span></span>
          </template>
          <template v-else>Nobody</template>
          <ComboboxItemIndicator class="ml-auto"><Check class="size-4" /></ComboboxItemIndicator>
        </ComboboxItem>
      </ComboboxViewport>
    </ComboboxList>
  </Combobox>
</template>
