<script setup lang="ts">
import { nextTick, onMounted, ref, useTemplateRef } from "vue";
import { CalendarSync, Copy, Loader2 } from "@lucide/vue";
import SettingsSection from "./SettingsSection.vue";
import ErrorState from "@/components/common/ErrorState.vue";
import LoadingState from "@/components/common/LoadingState.vue";
import HelpLink from "@/help/HelpLink.vue";
import {
  AlertDialog, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { useApiCall } from "@/composables/useApiCall";
import { useAppToast } from "@/composables/useAppToast";
import { fullDateTime, relativeTime } from "@/lib/relativeTime";
import { copyText } from "@/lib/ticketLink";
import { calendarFeedService } from "@/services/calendarFeed";

/**
 * The user's calendar feed (#260): off until turned on, and its address is shown once. What someone should know before
 * giving their calendar the address is always on the page, not only in the help.
 */
const toast = useAppToast();
/** undefined: not loaded yet; null: off. */
const since = ref<string | null>();
/** Only right after it was made. */
const address = ref("");
const { execute: load, error: loadError } = useApiCall(async () => ({ since: await calendarFeedService.since() }));
const { execute: make, loading: making } = useApiCall(() => calendarFeedService.newAddress(), { errorToast: true });
const { execute: end, loading: ending } = useApiCall(() => calendarFeedService.turnOff(), { errorToast: true });

async function refresh() {
  const result = await load();
  if (result) since.value = result.since;
}
onMounted(refresh);

const panel = useTemplateRef<HTMLElement>("panel");
/** What was clicked is gone afterwards: go on at the address, or at the button to turn it on again. */
async function focusNext() {
  await nextTick();
  panel.value?.querySelector<HTMLElement>("[data-next]")?.focus();
}

const asking = ref<"new" | "off" | null>(null);
/** Kept while the dialog closes, so its text doesn't change on the way out. */
const question = ref<"new" | "off">("new");
function ask(what: "new" | "off") {
  question.value = what;
  asking.value = what;
}

async function newAddress() {
  if (making.value) return;
  const made = await make();
  if (!made) return;
  since.value = made.since;
  address.value = made.address;
  if (asking.value) closeDone();
  else await focusNext();
}

async function turnOff() {
  if (ending.value || !(await end())) return;
  since.value = null;
  address.value = "";
  closeDone();
  toast.success("Calendar feed turned off");
}

let done = false;
function closeDone() {
  done = true;
  asking.value = null;
}
function onDialogClosed(event: Event) {
  if (!done) return; // cancelled: back to the button it came from
  done = false;
  event.preventDefault();
  void focusNext();
}

async function copy() {
  if (await copyText(address.value)) toast.success("Address copied");
  else toast.error("Couldn't copy. Select the address and copy it yourself.");
}
</script>

<template>
  <SettingsSection title="Calendar feed" description="See your due dates in Google Calendar, Outlook or Apple Calendar." data-testid="calendar-feed">
    <ErrorState v-if="loadError && since === undefined" :message="loadError.message" @retry="refresh" />
    <LoadingState v-else-if="since === undefined" :rows="2" label="Loading your calendar feed" />
    <div v-else ref="panel" class="flex flex-col gap-6 text-sm">
      <div v-if="address" class="flex flex-col gap-5" data-testid="feed-new">
        <div class="flex flex-col gap-1.5">
          <Label for="feed-address">Address</Label>
          <div class="flex items-center gap-2">
            <Input
              id="feed-address" :model-value="address" readonly class="font-mono text-xs" aria-describedby="feed-once" data-next data-testid="feed-address"
              @focus="($event.target as HTMLInputElement).select()"
            />
            <Button variant="outline" size="sm" data-testid="feed-copy" @click="copy"><Copy class="size-4" /> Copy</Button>
          </div>
          <p id="feed-once" class="font-medium">Add it to your calendar now: you see this address only once.</p>
        </div>
        <dl class="flex flex-col gap-3" data-testid="feed-steps">
          <div>
            <dt class="font-medium">Google Calendar</dt>
            <dd class="text-muted-foreground">On a computer: + next to Other calendars → From URL → paste the address → Add calendar.</dd>
          </div>
          <div>
            <dt class="font-medium">Outlook</dt>
            <dd class="text-muted-foreground">On the web: Add calendar → Subscribe from web → paste the address → Import.</dd>
          </div>
          <div>
            <dt class="font-medium">Apple Calendar</dt>
            <dd class="text-muted-foreground">On a Mac: File → New Calendar Subscription. On an iPhone: Calendars → Add Calendar → Add Subscription Calendar.</dd>
          </div>
        </dl>
      </div>
      <div v-else-if="since" class="flex flex-col gap-1" data-testid="feed-on">
        <p class="font-medium">Your calendar feed is on</p>
        <p class="text-muted-foreground">
          Address made <span :title="fullDateTime(since)">{{ relativeTime(since) }}</span>. We don't keep it, so we can't show it again. If you need it once more, make a new one.
        </p>
      </div>
      <p v-else class="text-muted-foreground" data-testid="feed-off">
        Get an address that you add to your own calendar once. From then on your calendar shows the tickets of My tasks that have a due date. When the date changes the event moves, and a ticket that is done or no longer yours goes away.
      </p>

      <div v-if="since" class="flex flex-wrap gap-2">
        <Button variant="outline" data-testid="feed-renew" @click="ask('new')">Make a new address</Button>
        <Button variant="outline" data-testid="feed-end" @click="ask('off')">Turn off</Button>
      </div>
      <Button v-else class="self-start" :disabled="making" data-next data-testid="feed-start" @click="newAddress">
        <Loader2 v-if="making" class="size-4 animate-spin" /><CalendarSync v-else class="size-4" /> Turn on
      </Button>

      <div class="border-t pt-5">
        <h4 class="font-medium">Good to know</h4>
        <ul class="mt-2 flex list-disc flex-col gap-1.5 pl-5 text-muted-foreground" data-testid="feed-notes">
          <li>Your calendar gets only the title and the due date of your tickets. The company behind your calendar, such as Google or Microsoft, keeps a copy of them.</li>
          <li>Anyone with the address can read it. Don't share it, and keep confidential things out of titles.</li>
          <li>Your calendar decides when it looks for changes. That can take a few hours, and sometimes more than a day.</li>
          <li>A new password, or connecting Google, turns the feed off.</li>
        </ul>
        <p class="mt-3"><HelpLink to="finding" section="your-due-dates-in-your-own-calendar" class="underline decoration-ring decoration-2 underline-offset-2 hover:text-foreground">More in the help</HelpLink></p>
      </div>
    </div>

    <AlertDialog :open="!!asking" @update:open="(open) => !open && !making && !ending && (asking = null)">
      <AlertDialogContent @close-auto-focus="onDialogClosed">
        <AlertDialogHeader>
          <AlertDialogTitle>{{ question === "new" ? "Make a new address?" : "Turn off the calendar feed?" }}</AlertDialogTitle>
          <AlertDialogDescription>
            {{ question === "new"
              ? "The address you have now stops working at once. Calendars that use it need the new one."
              : "The address stops working at once. Your calendar may keep showing the last dates it read until you remove the calendar there." }}
          </AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel :disabled="making || ending">Cancel</AlertDialogCancel>
          <Button :variant="question === 'new' ? 'default' : 'destructive'" :disabled="making || ending" data-testid="feed-confirm" @click="question === 'new' ? newAddress() : turnOff()">
            <Loader2 v-if="making || ending" class="size-4 animate-spin" /> {{ question === "new" ? "Make a new address" : "Turn off" }}
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  </SettingsSection>
</template>
