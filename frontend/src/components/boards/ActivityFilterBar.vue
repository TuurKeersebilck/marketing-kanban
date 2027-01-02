<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { ChevronDown, Search, X } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuRadioGroup,
  DropdownMenuRadioItem,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { AUTOMATION } from "@/lib/activity";
import { ACTIVITY_KIND_LABELS, NO_ACTIVITY_FILTERS, parseTicketNumber, type ActivityView } from "@/lib/activityFilters";
import { filterChip } from "@/lib/filters";
import { ACTIVITY_KINDS, AUTOMATION_ID, type ActivityKind } from "@/services/activity";
import type { UserRef } from "@/services/tickets";

/** Above the Activity page (#232): who, which ticket, what kind of change, and only deletions. */
const props = defineProps<{ view: ActivityView; people: UserRef[]; prefix: string }>();
const emit = defineEmits<{ change: [view: ActivityView] }>();

const set = (part: Partial<ActivityView>) => emit("change", { ...props.view, ...part });
const active = computed(() => [props.view.person, props.view.ticket, props.view.kind, props.view.deleted].some(Boolean));
/** Someone who isn't in the list (a link from another board) still shows that the filter is on. */
const person = computed(() =>
  props.view.person === AUTOMATION_ID ? AUTOMATION : (props.people.find((p) => p.id === props.view.person)?.displayName ?? "1 person"));

const keyOf = (ticket: number | null) => (ticket ? `${props.prefix}-${String(ticket).padStart(3, "0")}` : "");
/** What is typed; the address follows a moment later. A change from outside (Clear, going back) shows at once. */
const text = ref(keyOf(props.view.ticket));
const wrong = computed(() => !!text.value.trim() && !parseTicketNumber(text.value, props.prefix));
let timer: ReturnType<typeof setTimeout> | undefined;
watch(() => props.view.ticket, (ticket) => {
  if (ticket !== parseTicketNumber(text.value, props.prefix)) text.value = keyOf(ticket);
});
function onType(value: string | number) {
  text.value = String(value);
  clearTimeout(timer);
  timer = setTimeout(flush, 300);
}
function flush() {
  clearTimeout(timer);
  const ticket = parseTicketNumber(text.value, props.prefix);
  if (ticket !== props.view.ticket) set({ ticket });
}
function clear() {
  clearTimeout(timer);
  text.value = "";
  emit("change", NO_ACTIVITY_FILTERS);
}
onBeforeUnmount(() => clearTimeout(timer));
</script>

<template>
  <div class="flex flex-wrap items-center gap-1" role="group" aria-label="Filters" data-testid="activity-filters">
    <div class="relative w-full sm:mr-1 sm:w-56">
      <Search class="pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground" />
      <Input
        :model-value="text"
        type="search"
        :placeholder="`Ticket, like ${prefix}-012`"
        aria-label="Ticket"
        maxlength="20"
        autocomplete="off"
        :aria-invalid="wrong"
        :aria-describedby="wrong ? 'activity-ticket-hint' : undefined"
        :class="['h-8 pl-8 shadow-none', text && 'border-ring/70']"
        data-testid="activity-ticket"
        @update:model-value="onType"
        @keydown.enter.prevent="flush"
      />
    </div>
    <!-- One line that scrolls sideways on a phone, like the board's filters (#36). -->
    <div class="scrollbar-hidden -mx-4 flex w-[calc(100%+2rem)] gap-1 overflow-x-auto px-4 pt-1 *:shrink-0 sm:contents">
      <DropdownMenu>
        <DropdownMenuTrigger as-child>
          <Button size="sm" variant="ghost" :class="filterChip(!!view.person)" data-testid="activity-person">
            <span class="max-w-40 truncate">{{ view.person ? person : "Person" }}</span>
            <ChevronDown class="size-3.5 opacity-60" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="start" class="max-h-80 w-56 overflow-y-auto">
          <DropdownMenuRadioGroup :model-value="view.person ?? ''" @update:model-value="(id) => set({ person: String(id) || null })">
            <DropdownMenuRadioItem value="">Everyone</DropdownMenuRadioItem>
            <DropdownMenuSeparator />
            <DropdownMenuRadioItem v-for="p in people" :key="p.id" :value="p.id" data-testid="activity-person-option">
              <span class="truncate">{{ p.displayName }}</span>
            </DropdownMenuRadioItem>
            <DropdownMenuSeparator v-if="people.length" />
            <DropdownMenuRadioItem :value="AUTOMATION_ID" data-testid="activity-automation">{{ AUTOMATION }}</DropdownMenuRadioItem>
          </DropdownMenuRadioGroup>
        </DropdownMenuContent>
      </DropdownMenu>
      <DropdownMenu>
        <DropdownMenuTrigger as-child>
          <Button size="sm" variant="ghost" :class="filterChip(!!view.kind)" data-testid="activity-kind">
            {{ view.kind ? ACTIVITY_KIND_LABELS[view.kind] : "Kind of change" }}
            <ChevronDown class="size-3.5 opacity-60" />
          </Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="start" class="max-h-80 w-56 overflow-y-auto">
          <DropdownMenuRadioGroup :model-value="view.kind ?? ''" @update:model-value="(kind) => set({ kind: (kind || null) as ActivityKind | null })">
            <DropdownMenuRadioItem value="">Everything</DropdownMenuRadioItem>
            <DropdownMenuSeparator />
            <DropdownMenuRadioItem v-for="kind in ACTIVITY_KINDS" :key="kind" :value="kind" :data-testid="`activity-kind-${kind}`">
              {{ ACTIVITY_KIND_LABELS[kind] }}
            </DropdownMenuRadioItem>
          </DropdownMenuRadioGroup>
        </DropdownMenuContent>
      </DropdownMenu>
      <Button
        size="sm"
        variant="ghost"
        :class="filterChip(view.deleted)"
        :aria-pressed="view.deleted"
        data-testid="activity-deleted"
        @click="set({ deleted: !view.deleted })"
      >
        Only deletions
      </Button>
      <Button v-if="active" size="sm" variant="ghost" class="h-8 px-2 text-muted-foreground hover:text-foreground" data-testid="activity-clear" @click="clear">
        <X class="size-4" /> Clear
      </Button>
    </div>
    <p v-if="wrong" id="activity-ticket-hint" role="status" class="w-full text-xs text-muted-foreground" data-testid="activity-ticket-hint">
      Type a ticket's key, like {{ prefix }}-012, or just its number.
    </p>
  </div>
</template>
