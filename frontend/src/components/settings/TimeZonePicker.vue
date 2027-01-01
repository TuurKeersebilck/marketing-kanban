<script setup lang="ts">
import { computed, ref } from "vue";
import { Check, ChevronsUpDown } from "@lucide/vue";
import { useFilter } from "reka-ui";
import { Button } from "@/components/ui/button";
import {
  Combobox,
  ComboboxAnchor,
  ComboboxEmpty,
  ComboboxInput,
  ComboboxItem,
  ComboboxItemIndicator,
  ComboboxList,
  ComboboxTrigger,
  ComboboxViewport,
} from "@/components/ui/combobox";

const model = defineModel<string>({ required: true });
defineProps<{ disabled?: boolean; id?: string }>();

/** The browser's IANA list (the server accepts exactly these). "UTC" isn't always in it. */
const zones = ["UTC", ...Intl.supportedValuesOf("timeZone").filter((z) => z !== "UTC")];
const label = (zone: string) => zone.replaceAll("_", " ");

const search = ref("");
const { contains } = useFilter({ sensitivity: "base" });
/** Capped: rendering all ~400 rows on every keystroke is slow on phones. */
const MAX_SHOWN = 50;
const matches = computed(() => {
  const term = search.value.trim().replaceAll(" ", "_");
  // Without a search the chosen one comes first: it can be far down the list.
  const found = term ? zones.filter((z) => contains(z, term)) : [model.value, ...zones.filter((z) => z !== model.value)];
  return found.slice(0, MAX_SHOWN);
});
</script>

<template>
  <Combobox v-model="model" :ignore-filter="true" :disabled="disabled">
    <ComboboxAnchor as-child class="w-full sm:w-80">
      <ComboboxTrigger as-child>
        <Button :id="id" variant="outline" class="w-full justify-between font-normal sm:w-80" data-testid="timezone-trigger">
          <span class="truncate">{{ label(model) }}</span>
          <ChevronsUpDown class="size-4 opacity-50" />
        </Button>
      </ComboboxTrigger>
    </ComboboxAnchor>
    <ComboboxList class="w-(--reka-combobox-trigger-width) min-w-64" align="start">
      <!-- Without display-value it starts with the chosen timezone, and typing goes behind that. -->
      <ComboboxInput v-model="search" :display-value="() => ''" placeholder="Search timezone..." data-testid="timezone-search" />
      <ComboboxEmpty class="py-6 text-center text-sm text-muted-foreground">No timezone found.</ComboboxEmpty>
      <ComboboxViewport class="max-h-64 p-1">
        <ComboboxItem v-for="zone in matches" :key="zone" :value="zone" :data-testid="`timezone-${zone}`">
          {{ label(zone) }}
          <ComboboxItemIndicator class="ml-auto"><Check class="size-4" /></ComboboxItemIndicator>
        </ComboboxItem>
      </ComboboxViewport>
    </ComboboxList>
  </Combobox>
</template>
