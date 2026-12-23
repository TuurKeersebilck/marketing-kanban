<script setup lang="ts">
import HelpLink from "../HelpLink.vue";
</script>

<template>
  <h3>Assignees</h3>
  <p>Assign people in the side panel, or with the person button on a card. A ticket can have several assignees. You can assign the board's members and Workspace Admins. Disabled accounts can't be picked; where they are still assigned, they show struck through.</p>
  <p>Someone removed from a board stops being an assignee on its tickets (this shows in each ticket's activity). So does a Workspace Admin who is made a Member, on the boards they aren't on.</p>

  <h3>Reporter</h3>
  <p>The reporter is the person who asked for the work. That is whoever created the ticket, until someone changes it in the side panel: handy when you make a ticket for a colleague. There is always exactly one, and the reporter watches the ticket. Someone who leaves the board stays the reporter by name, but stops watching. "Created by" at the bottom of the ticket never changes.</p>

  <h3>Swimlanes: group by assignee</h3>
  <p>On the board, <strong>Group by: Assignee</strong> gives each person a row (a lane), plus an Unassigned lane. A ticket with several assignees appears in each of their lanes, marked as shared. The app remembers your choice per board, in this browser.</p>
  <p>Dragging a single-assignee ticket to another lane reassigns it. To create tickets, switch back to Group by: Status.</p>

  <h3>Watchers</h3>
  <p>Watchers get emails about a ticket's changes (see <HelpLink to="notifications">Notifications and reminders</HelpLink>). The person who created a ticket watches it, and so do its reporter and everyone assigned to it. At the top of the side panel, the <strong>eye</strong> starts or stops watching for yourself (it is coloured while you watch). Next to it you see who else watches; click there to add or remove someone.</p>
</template>
