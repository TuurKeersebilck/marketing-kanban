<script setup lang="ts">
import HelpLink from "../HelpLink.vue";
</script>

<template>
  <h3>Labels</h3>
  <p>Labels sort tickets by theme, channel or campaign. Each board has its own labels, with a name and a colour. Add them to a ticket in the side panel: type to find one, or type a new name and choose <strong>Create label</strong> (anyone on the board can; it gets a colour of its own). They show as coloured chips on the card. Board Admins rename, recolour and delete labels in <strong>Board settings → Labels</strong>. Deleting a label removes it from every ticket; restoring it within 30 days puts it back on them (see <HelpLink to="archive">Archive or delete</HelpLink>).</p>

  <h3>Filters</h3>
  <p>The bar above the board, the Backlog tab and the Calendar narrows what you see:</p>
  <ul>
    <li><strong>Assigned to me</strong>, <strong>Assignee</strong> (or Unassigned), <strong>Label</strong>, <strong>Priority</strong> (or none) and <strong>Due</strong> (Overdue, This week, No due date).</li>
    <li>Choices within one filter add up (Ann <em>or</em> Bob); different filters narrow down (Ann's tickets <em>and</em> High priority).</li>
    <li>"This week" is today through Sunday.</li>
    <li><strong>Clear</strong> removes every filter.</li>
  </ul>
  <p>Filters are part of the page address: copy it to share a filtered board. "Assigned to me" in a shared link shows each person their own tickets. The Archived tab ignores filters.</p>

  <h3>Searching</h3>
  <p><strong>Search this board</strong>, in the filter bar, finds tickets on the board by key, title, description or what was said in a comment. Use it rather than the find of your browser: a long column shows its next cards only when you scroll, and the browser finds only what is shown.</p>
  <p>To search every board you can see, press <kbd>Ctrl</kbd> + <kbd>K</kbd> (<kbd>Cmd</kbd> + <kbd>K</kbd> on a Mac) or click <strong>Search tickets</strong> at the top. Type a key (<code>SOC-12</code>, <code>soc12</code> or just <code>12</code>) or at least two characters of a title, description or comment, then press <kbd>Enter</kbd> or click a result. Tickets with the words in their title come first, those with only a comment last. Archived tickets are found too, marked as archived.</p>

  <h3>My tasks</h3>
  <p><RouterLink to="/my-tasks">My tasks</RouterLink>, at the top of the sidebar, lists every open ticket assigned to you on all your boards, grouped by due date: Overdue, Today, This week, Later and No due date. Change a ticket's status right there; moving it to Done takes it off the list.</p>

  <h3>Calendar</h3>
  <p>The <strong>Calendar</strong> tab of a board shows its tickets on their due date, done and backlog ones too. <RouterLink to="/calendar">Calendar</RouterLink>, in the sidebar, shows those of all your boards together. Choose a month or a week; a day with more tickets than fit has a <strong>+3 more</strong> that opens the whole day. Tickets without a due date and archived tickets aren't on it.</p>
  <ul>
    <li>Drag a ticket to another day to change its due date. <strong>Undo</strong> on the message puts it back, and <kbd>Esc</kbd> stops a drag. Everyone who follows the ticket is told, as with any change of the due date.</li>
    <li>The filters work here too. The calendar of all boards has a <strong>Board</strong> filter, and no labels: those belong to one board.</li>
    <li>On a phone you see a list of the days that have tickets. Change a due date in the ticket there.</li>
  </ul>
</template>
