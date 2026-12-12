<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { useRouter } from "vue-router";
import { Bell } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { inboxService, type InboxItem } from "@/services/inbox";
import { watchInbox } from "@/services/live";
import { relativeTime } from "@/lib/relativeTime";
import { useAppToast } from "@/composables/useAppToast";

/**
 * The bell (#95): every notification about tickets, also those not emailed. Reads the inbox when mounted,
 * when opened, when the server says it changed, and when the tab comes back.
 */
const router = useRouter();
const toast = useAppToast();
const items = ref<InboxItem[]>([]);
const unread = ref(0);
const failed = ref(false);
const open = ref(false);
let loading: Promise<void> | null = null;
let again = false;

const badge = computed(() => (unread.value > 99 ? "99+" : String(unread.value)));
const label = computed(() => (unread.value ? `Notifications, ${unread.value} unread` : "Notifications"));

/** One read at a time; a change meanwhile reads once more after it, so the last answer is the newest. */
function load(): Promise<void> {
  if (loading) {
    again = true;
    return loading;
  }
  loading = (async () => {
    do {
      again = false;
      try {
        const inbox = await inboxService.get();
        items.value = inbox.items;
        unread.value = inbox.unread;
        failed.value = false;
      } catch {
        failed.value = true;
      }
    } while (again);
  })().finally(() => (loading = null));
  return loading;
}

async function openItem(item: InboxItem) {
  const wasUnread = items.value.filter((i) => i.ticketId === item.ticketId && !i.read).length;
  for (const i of items.value) if (i.ticketId === item.ticketId) i.read = true;
  unread.value = Math.max(0, unread.value - wasUnread);
  void router.push(`/b/${item.boardPrefix}/${item.ticketKey}`);
  try {
    await inboxService.read(item.id);
  } catch {
    void load(); // gone meanwhile (removed from the board): show what is there now
  }
}

async function readAll() {
  const before = items.value.map((i) => i.read);
  const count = unread.value;
  for (const i of items.value) i.read = true;
  unread.value = 0;
  try {
    await inboxService.readAll();
  } catch {
    items.value.forEach((i, n) => (i.read = before[n] ?? i.read));
    unread.value = count;
    toast.error("Couldn't mark them as read. Try again.");
  }
}

function onOpenChange(value: boolean) {
  open.value = value;
  if (value) void load();
}

const onVisible = () => {
  if (document.visibilityState === "visible") void load();
};
let stop: (() => void) | undefined;
onMounted(() => {
  void load();
  stop = watchInbox(() => void load());
  document.addEventListener("visibilitychange", onVisible);
});
onBeforeUnmount(() => {
  stop?.();
  document.removeEventListener("visibilitychange", onVisible);
});
</script>

<template>
  <DropdownMenu :open="open" @update:open="onOpenChange">
    <DropdownMenuTrigger as-child>
      <Button variant="ghost" size="icon" class="relative size-8 shrink-0" :aria-label="label" data-testid="bell">
        <Bell class="size-4" />
        <span
          v-if="unread"
          class="absolute -top-0.5 -right-0.5 flex h-4 min-w-4 items-center justify-center rounded-full bg-primary px-1 text-[10px] font-semibold leading-none text-primary-foreground"
          data-testid="bell-count"
          aria-hidden="true"
        >{{ badge }}</span>
      </Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" class="w-[min(24rem,calc(100vw-1rem))] p-0" data-testid="bell-menu">
      <div class="flex items-center justify-between gap-2 border-b px-3 py-2">
        <span class="text-sm font-medium">Notifications</span>
        <Button variant="ghost" size="sm" class="h-7 px-2 text-xs" :disabled="!unread" data-testid="bell-read-all" @click="readAll">
          Mark all as read
        </Button>
      </div>
      <div class="max-h-[min(28rem,70vh)] overflow-y-auto p-1">
        <p v-if="failed && !items.length" class="px-3 py-6 text-center text-sm text-muted-foreground">
          Couldn't load your notifications.
        </p>
        <p v-else-if="!items.length" class="px-3 py-6 text-center text-sm text-muted-foreground" data-testid="bell-empty">
          Nothing yet. Changes to tickets you watch, mentions and reminders show up here.
        </p>
        <DropdownMenuItem
          v-for="item in items"
          :key="item.id"
          class="flex items-start gap-2 px-2 py-2"
          :data-testid="`bell-item-${item.id}`"
          :data-read="item.read"
          @select="openItem(item)"
        >
          <span
            class="mt-1.5 size-2 shrink-0 rounded-full"
            :class="item.read ? 'bg-transparent' : 'bg-primary'"
            :aria-label="item.read ? undefined : 'Unread'"
          />
          <span class="min-w-0 flex-1">
            <span class="block truncate text-xs text-muted-foreground">
              <span class="font-mono">{{ item.ticketKey }}</span> {{ item.ticketTitle }}
            </span>
            <span class="line-clamp-2 text-sm" :class="item.read ? 'text-muted-foreground' : ''">
              <template v-if="item.actor"><span class="font-medium">{{ item.actor.displayName }}</span>{{ " " }}</template>{{ item.text }}
            </span>
            <span class="block text-xs text-muted-foreground">{{ relativeTime(item.createdAt) }}</span>
          </span>
        </DropdownMenuItem>
      </div>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
