<script setup lang="ts">
import HelpLink from "../HelpLink.vue";
</script>

<template>
  <p>A <strong>board</strong> holds the work of one team or stream, for example "Social" or "Website". The sidebar lists the boards you are on; Workspace Admins see every board. <RouterLink to="/">Home</RouterLink> shows the same boards with how many tickets are open, done and in the backlog, and links to the ones assigned to you and the overdue ones.</p>

  <h3>Creating a board</h3>
  <p>Only Workspace Admins can create a new board: click the <strong>+</strong> next to Boards in the sidebar, or <strong>Create board</strong> on <RouterLink to="/">Home</RouterLink>. Type a name, and change the suggested prefix if you like. You become the board's first Board Admin, and add the others in its settings.</p>

  <h3>Ticket keys and the prefix</h3>
  <p>Every board has a short prefix of 2 to 6 letters, such as <code>SOC</code>. Its tickets are numbered from 1 and get keys like <code>SOC-001</code>, <code>SOC-012</code> or <code>SOC-1000</code>. A number is never used twice on a board, not even after a ticket is deleted, so a key you shared always means the same ticket.</p>
  <p>The prefix can only change while the board has never had a ticket, and only a Workspace Admin can change it. Anyone who manages the board can rename it at any time.</p>

  <h3>Coming from Trello</h3>
  <p>Bring a Trello board along with <strong>Import a board</strong>, at the bottom of the window for a new board. In Trello, open the board's menu, choose <strong>Print, export and share</strong> and then <strong>Export as JSON</strong>; that file is what you choose here.</p>
  <ul>
    <li>You first see what comes along, and nothing is saved until you import it. Say what each list is for, and who the people on the cards are here: everyone you choose becomes a member of the new board. Nobody hears about each ticket, but reminders about due dates start as for any other.</li>
    <li>Lists become columns and cards become tickets, in the same order and with new numbers. Descriptions, labels, due dates and comments come along, comments with their own date. Checklists are at the bottom of the description, ticks included.</li>
    <li>Archived cards, and cards in archived lists, are under <strong>Archived</strong>.</li>
    <li>Files don't come along, only their names: Trello doesn't put them in the export. It also leaves out older comments of a busy board. What is in custom fields and votes stays in Trello.</li>
    <li>It is always a new board. Not what you wanted? Archive and delete it, and import again.</li>
  </ul>

  <h3>Opening the board settings</h3>
  <p><strong>Board settings</strong> is at the top right of the board (on a phone only its gear shows). Board Admins and Workspace Admins see it; on an archived board only Workspace Admins do. It has the board's name and subtitle, columns, labels, fields, description templates, auto-archive, members and activity. Who can change what is on <HelpLink to="roles">Roles and permissions</HelpLink>.</p>

  <h3>A subtitle under the board's title</h3>
  <p>Say what the board is for, or link to the plan or the shared folder: in <strong>Board settings → General</strong>, Board Admins type it in <strong>Subtitle</strong>. It saves itself when you leave the field, and everyone on the board sees it under the title.</p>
  <p>It is one line of plain text. An address that starts with <code>https://</code> or <code>www.</code> becomes a link that opens in a new tab; a long one is shown shortened. Empty the field to take the subtitle away.</p>

  <h3>Members, and leaving a board</h3>
  <p><strong>Board settings → Members</strong> shows who is on the board. Board Admins add people there, choose whether each is a Member or an Admin of the board, and take people off it with the button at the end of their row.</p>
  <p>To leave a board, a Board Admin uses that button on their own row. The only Board Admin makes someone else Board Admin first. Are you a Board Member? Then ask a Board Admin to take you off. Whoever leaves is no longer assigned to the board's tickets and stops watching them.</p>
  <p>A Workspace Admin can always leave, but still sees every board. That is why they stay assigned to its tickets and keep watching them.</p>

  <h3>Columns and their categories</h3>
  <p>Columns show where a ticket stands. A new board starts with <strong>Backlog, To Do, In Progress, Review</strong> and <strong>Done</strong>. Board Admins change them right on the board: the <strong>⋯</strong> menu on a column header (it appears when you point at the column; on a phone it is always there) renames it, changes its category, moves it left or right, or deletes it; <strong>+ Add column</strong> after the last column adds one; and dragging a column header moves the column. <strong>Board settings → Columns</strong> does the same in a list, and is where the Backlog column is renamed.</p>
  <p>Each column has a <strong>category</strong> that tells the app what it means:</p>
  <ul>
    <li><strong>Backlog</strong>: ideas and work not planned yet. Every board has exactly one, shown on its own Backlog tab, not on the board.</li>
    <li><strong>To do</strong>: planned, not started.</li>
    <li><strong>In progress</strong>: being worked on (In Progress and Review both are).</li>
    <li><strong>Done</strong>: finished.</li>
  </ul>

  <h3>What Done means</h3>
  <p>A ticket that enters a Done column counts as <strong>completed</strong>: it is never shown as overdue, gets no due-date reminders, and leaves <RouterLink to="/my-tasks">My tasks</RouterLink>. Moving it out of Done reopens it. A board always keeps at least one Done column.</p>

  <h3>Changing columns</h3>
  <ul>
    <li>A column that still has tickets (archived ones too) can't be deleted: move them first.</li>
    <li>The Backlog column can be renamed, but not moved, recategorised or deleted.</li>
    <li>Changing a column's category to or from Done completes or reopens its tickets.</li>
  </ul>
  <h3>Which fields a ticket shows</h3>
  <p>Not every team uses everything. In <strong>Board settings → Fields</strong>, Board Admins put the ticket's properties (assignees, reporter, labels, due date and priority) in their own order: drag them, or use the arrows. The switch hides one. It is the same for everyone on the board.</p>
  <p>Hiding a field only takes it out of sight. What was filled in stays, and reminders, notifications and filters keep working. A ticket that has something in a hidden field says so under the others, for example <strong>2 hidden fields</strong>: click it to see them.</p>

  <h3>Fields of your own</h3>
  <p>Does the team need something else on every ticket, like a budget, a channel or a campaign? <strong>Add field</strong> in the same place gives every ticket on that board an extra field. Choose what goes in it: text, a number, a date, a dropdown with your own options, or a checkbox. That choice is final; the name and the options can change later, and tickets keep what is filled in.</p>
  <p>Anyone who can edit tickets fills them in, and it is never required. They are in the ticket itself, not on the cards, in search or in filters. A date field is only a date: for reminders, use the due date. A board can have 20.</p>
  <p>The pencil opens a field to rename it, change its options or delete it. Deleting a field or an option also deletes it from the tickets that have it, and says first how many those are. A deleted field can be restored for 30 days (see <HelpLink to="archive">Archive or delete</HelpLink>), a removed option can't. To keep it, hide the field instead.</p>

  <h3>Description templates</h3>
  <p>Do you type the same headings or checklist in every newsletter ticket? Board Admins create templates in <strong>Board settings → Description templates</strong>: <strong>Add template</strong> saves such a text under a name. Everyone who can edit tickets on the board can then start an empty description from it. A template has text, lists and links, but no images, and a board can have 20. Changing or deleting a template never changes tickets that started from it.</p>

  <h3>What happened on the board</h3>
  <p><strong>Board settings → Activity</strong> shows every change on the board, newest first: who did what and when, with the old and the new value, and a link to the ticket. Only Board Admins and Workspace Admins see it.</p>
  <ul>
    <li>It has the history of all tickets, and the changes to the board itself: columns, labels, fields, description templates, recurring tickets, members and their roles, and the board's settings.</li>
    <li>Look for a <strong>person</strong>, a <strong>ticket</strong> (its key or just the number) or a <strong>kind of change</strong>. They work together. What the app did itself, like auto-archive, is under <strong>Automation</strong>.</li>
    <li>A deletion has <strong>Restore</strong> next to it for 30 days, and <strong>Only deletions</strong> shows everything that can still come back (see <HelpLink to="archive">Archive or delete</HelpLink>). Anything else you change back yourself: the old value is there. Of a description it only says that it changed.</li>
    <li>Deleting a label or taking someone off the board is one line, however many tickets it touches. Look for one ticket to see what it did there.</li>
  </ul>
</template>
