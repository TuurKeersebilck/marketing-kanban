<script setup lang="ts">
import { computed } from "vue";
import { CalendarPlus, Download, ExternalLink } from "@lucide/vue";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { googleCalendarUrl, icsFile, outlookCalendarUrl, type CalendarEvent } from "@/lib/calendar";

/** Puts a ticket's due date in someone's own calendar (#155). Changes nothing on the ticket. */
const props = defineProps<{ event: CalendarEvent; fileName: string; disabled?: boolean }>();

const links = computed(() => [
  { id: "google", label: "Google Calendar", href: googleCalendarUrl(props.event) },
  { id: "outlook-work", label: "Outlook (work or school)", href: outlookCalendarUrl(props.event, "work") },
  { id: "outlook-personal", label: "Outlook.com (personal)", href: outlookCalendarUrl(props.event, "personal") },
]);

function download() {
  const url = URL.createObjectURL(new Blob([icsFile(props.event)], { type: "text/calendar;charset=utf-8" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = props.fileName;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 60_000); // the browser may still be reading it
}
</script>

<template>
  <DropdownMenu>
    <DropdownMenuTrigger as-child>
      <Button
        variant="ghost"
        size="sm"
        class="shrink-0 text-muted-foreground hover:text-foreground"
        :disabled="disabled"
        aria-label="Add to calendar"
        title="Add to calendar"
        data-testid="add-to-calendar"
      >
        <CalendarPlus class="size-4" aria-hidden="true" /><span class="max-sm:hidden @5xl:hidden" aria-hidden="true">Add to calendar</span>
      </Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" class="w-60">
      <DropdownMenuItem v-for="link in links" :key="link.id" as-child>
        <a :href="link.href" target="_blank" rel="noopener noreferrer" :data-testid="`calendar-${link.id}`">
          <ExternalLink aria-hidden="true" /> {{ link.label }}<span class="sr-only"> (opens in a new tab)</span>
        </a>
      </DropdownMenuItem>
      <DropdownMenuItem data-testid="calendar-ics" @select="download">
        <Download aria-hidden="true" /> Download .ics (Apple, other)
      </DropdownMenuItem>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
