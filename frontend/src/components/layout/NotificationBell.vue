<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { useRouter } from "vue-router";
import { AlarmClock, Bell } from "@lucide/vue";
import BoardMark from "@/components/common/BoardMark.vue";
import UserAvatar from "@/components/common/UserAvatar.vue";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { inboxService, type InboxItem } from "@/services/inbox";
import { watchInbox } from "@/services/live";
import { relativeTime } from "@/lib/relativeTime";
import { useAppToast } from "@/composables/useAppToast";
import { vAutoAnimate } from "@/lib/autoAnimate";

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
  // One that just dropped off the list can still be under the pointer while it fades out (#174).
  if (!items.value.some((i) => i.id === item.id)) return;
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
  for (const i of items.value) i.read = true;
  unread.value = 0;
  try {
    await inboxService.readAll();
  } catch {
    toast.error("Couldn't mark them as read. Try again.");
  }
  // The server's state, not a guess: the list may have changed meanwhile.
  await load();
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
      <Button variant="ghost" size="icon" class="relative size-9 shrink-0 rounded-full text-muted-foreground hover:text-foreground" :aria-label="label" data-testid="bell">
        <Bell class="size-[1.125rem]" />
        <span
          v-if="unread"
          class="absolute top-0 right-0 flex h-4 min-w-4 items-center justify-center rounded-full bg-highlight px-1 text-[10px] font-bold leading-none text-highlight-foreground ring-2 ring-background tabular-nums"
          data-testid="bell-count"
          aria-hidden="true"
        >{{ badge }}</span>
      </Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" :side-offset="6" class="w-[min(25rem,calc(100vw-1rem))] p-0" data-testid="bell-menu">
      <div class="flex items-center justify-between gap-2 px-4 pt-3 pb-2">
        <span class="flex items-center gap-2">
          <span class="font-display text-[0.9375rem] font-semibold">Notifications</span>
          <span v-if="unread" class="rounded-full bg-highlight px-1.5 py-px text-[11px] font-semibold text-highlight-foreground tabular-nums" aria-hidden="true">{{ badge }} new</span>
        </span>
        <Button variant="ghost" size="sm" class="h-7 px-2 text-xs text-muted-foreground hover:text-foreground" :disabled="!unread" data-testid="bell-read-all" @click="readAll">
          Mark all as read
        </Button>
      </div>
      <!-- A notification that comes in while it is open slides in (#174). -->
      <div v-auto-animate class="max-h-[min(28rem,70vh)] overflow-x-hidden overflow-y-auto px-1.5 pb-1.5">
        <p v-if="failed && !items.length" class="px-3 py-8 text-center text-sm text-muted-foreground">
          Couldn't load your notifications.
        </p>
        <div v-else-if="!items.length" class="flex flex-col items-center gap-3 px-6 py-8 text-center" data-testid="bell-empty">
          <span class="relative flex size-10 items-center justify-center" aria-hidden="true">
            <span class="absolute inset-1 -rotate-6 rounded-lg bg-highlight/70 dark:bg-highlight/20" />
            <Bell class="relative size-5 text-foreground" />
          </span>
          <p class="text-sm text-muted-foreground text-pretty">
            Nothing yet. Changes to tickets you watch, mentions and reminders show up here.
          </p>
        </div>
        <DropdownMenuItem
          v-for="item in items"
          :key="item.id"
          class="group/note relative items-start gap-3 rounded-lg px-2.5 py-2.5"
          :class="item.read ? '' : 'bg-highlight/12 focus:bg-highlight/25 dark:bg-highlight/[0.06] dark:focus:bg-highlight/12'"
          :data-testid="`bell-item-${item.id}`"
          :data-read="item.read"
          @select="openItem(item)"
        >
          <UserAvatar v-if="item.actor" :name="item.actor.displayName" :url="item.actor.avatarUrl" class="mt-0.5 size-7 text-[10px]" aria-hidden="true" />
          <span v-else class="mt-0.5 flex size-7 shrink-0 items-center justify-center rounded-full bg-muted" aria-hidden="true">
            <AlarmClock class="size-3.5 text-muted-foreground" />
          </span>
          <span class="min-w-0 flex-1">
            <span class="line-clamp-2 text-sm leading-snug" :class="item.read ? 'text-muted-foreground' : 'text-foreground'">
              <template v-if="item.actor"><span :class="item.read ? 'font-medium' : 'font-semibold'">{{ item.actor.displayName }}</span>{{ " " }}</template>{{ item.text }}
            </span>
            <span class="mt-1 flex min-w-0 items-center gap-1.5 text-xs text-muted-foreground">
              <BoardMark :prefix="item.boardPrefix" class="size-4 rounded-[4px] text-[7px]" />
              <span class="shrink-0 font-mono">{{ item.ticketKey }}</span>
              <span class="truncate">{{ item.ticketTitle }}</span>
            </span>
          </span>
          <span class="flex shrink-0 flex-col items-end gap-1.5 pt-0.5">
            <span class="text-[11px] whitespace-nowrap text-muted-foreground">{{ relativeTime(item.createdAt) }}</span>
            <span
              class="size-2 rounded-full"
              :class="item.read ? 'bg-transparent' : 'bg-ring dark:bg-highlight'"
              :aria-label="item.read ? undefined : 'Unread'"
            />
          </span>
        </DropdownMenuItem>
      </div>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
