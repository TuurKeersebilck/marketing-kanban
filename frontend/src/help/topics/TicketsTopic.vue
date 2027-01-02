<script setup lang="ts">
import HelpLink from "../HelpLink.vue";
</script>

<template>
  <h3>Creating tickets</h3>
  <p>Click <strong>+ Add ticket</strong> at the bottom of a column (in an empty column it fills the column), type a title and press <kbd>Enter</kbd>. The box stays open, so you can type the next one straight away. A new ticket goes to the bottom of its column.</p>

  <h3>The side panel</h3>
  <p>Click a card to open the ticket in the side panel. The address changes to the ticket's key (for example <code>/b/SOC/SOC-012</code>), so you can send it to someone: <strong>Copy link</strong> at the top of the panel copies it for you. <kbd>Esc</kbd> or the close button closes the panel.</p>
  <p>On a computer the panel takes two thirds of the window. The button with the two arrows next to the close button shows the ticket <strong>full screen</strong>, and back. The app remembers your choice in this browser. When there is room, the ticket's properties sit on the right of the description.</p>
  <p>There is no save button: every field saves by itself. Next to the ticket's key, the panel shows <strong>Saving…</strong> while a change is on its way and <strong>Saved</strong> once it is kept. <strong>Not saved</strong> means it didn't arrive: when the connection dropped your change stays in the field and <strong>Retry</strong> sends it again; when the value was refused (too long, for example), the field shows what is saved.</p>
  <ul>
    <li><strong>Title</strong>: saved when you press <kbd>Enter</kbd> or click away. Up to 200 characters.</li>
    <li><strong>Status</strong>: pick a column; the ticket goes to the bottom of it.</li>
    <li><strong>Assignees, labels and watchers</strong>: see <HelpLink to="people">Assignees, swimlanes and watchers</HelpLink> and <HelpLink to="finding">Labels, filters and search</HelpLink>.</li>
    <li><strong>Due date</strong> and <strong>priority</strong> (Low, Medium, High, Urgent, or none): saved when you change them.</li>
    <li><strong>Add to calendar</strong>, next to a due date, puts it in your own calendar as an all-day event: Google Calendar and Outlook open with the event filled in, and <strong>Download .ics</strong> is for Apple Calendar and other apps. It is a one-time copy: when the due date changes later, the event in your calendar doesn't move. For one that does, turn on the <RouterLink to="/settings/calendar">calendar feed</RouterLink>.</li>
    <li><strong>Description</strong>: saved a second after you stop typing. See <HelpLink to="writing">Descriptions, comments and files</HelpLink>.</li>
  </ul>
  <p>The <strong>Activity</strong> section lists comments and every change to the ticket, newest first.</p>

  <h3>Duplicating a ticket</h3>
  <p>Is a new ticket almost the same as an earlier one? Choose <strong>Duplicate</strong> in the <strong>⋯</strong> menu of its card or backlog row, or at the bottom of the side panel. The copy comes right below the original with "(copy)" behind its title, and <strong>Open</strong> in the message opens it. A copy of a done or archived ticket goes to the bottom of the first To do column.</p>
  <ul>
    <li><strong>Copied</strong>: the title, description, priority, labels, the board's own fields and the assignees who are still on the board. They are told that you assigned them. Checklists start again with nothing ticked.</li>
    <li><strong>Not copied</strong>: the due date, comments, attached files, watchers and activity. You are the reporter of the copy.</li>
  </ul>
  <p>For a ticket that comes back on a schedule, use <HelpLink to="recurring">Recurring tickets</HelpLink>.</p>

  <h3>What a card shows</h3>
  <p>A card's date turns <strong>red</strong> when it is overdue (before today) and <strong>amber</strong> when it is due today or tomorrow. "Today" follows the workspace's timezone, which a Workspace Admin sets in <strong>Settings → Workspace → General</strong>. Tickets in a Done column never show as overdue.</p>
  <p>Small icons next to the date show what is inside without opening the ticket: a description, checklist progress such as <strong>2/5</strong> (green once everything is ticked), the number of comments and the number of attached files.</p>

  <h3>Working together</h3>
  <p>Boards update live: when someone adds, edits, moves or deletes a ticket, you see it without reloading. If someone changes a ticket you have open, their change appears in the fields you haven't touched, and what you are typing stays.</p>
  <p>When you both changed the same field, whoever saves second is told that someone else changed the ticket at the same time: it reloads with their change, and you make yours again. Nobody overwrites the other without noticing. Changes to different fields are simply combined.</p>

  <h3>Board or list</h3>
  <p>Next to the tabs of a board (on a phone: next to its name) you choose how the Board tab shows your tickets: <strong>Board</strong>, with cards in columns, or <strong>List</strong>, with a line per ticket under each column. The tickets, filters and search are the same. Your choice is remembered for this board, in this browser.</p>

  <h3>Changing several tickets at once</h3>
  <p>In the list and on the Backlog tab each ticket has a box. Tick the ones you want and a bar appears at the bottom: move them to a column, assign or unassign someone, add or remove a label, set the priority or the due date, or archive them.</p>
  <ul>
    <li>Hold <kbd>Shift</kbd> and click a second box to tick everything in between. The box next to a column's name ticks the whole column. At most 100 tickets at a time.</li>
    <li>In the menus a tick means all of them have it, a dash only some. Choose one with a dash to give it to all.</li>
    <li><strong>Undo</strong> on the message puts moved and archived tickets back where they were.</li>
    <li><strong>Clear</strong> or <kbd>Esc</kbd> unticks everything. A ticket that a filter hides is unticked too, so you never change one you don't see.</li>
    <li>It counts as changing each ticket yourself: everyone who follows them is told, in one email for all of them.</li>
  </ul>
</template>
