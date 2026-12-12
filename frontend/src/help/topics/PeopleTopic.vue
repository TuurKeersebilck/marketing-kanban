<script setup lang="ts">
import HelpLink from "../HelpLink.vue";
</script>

<template>
  <h3>Assignees</h3>
  <p>Assign people in the side panel, or with the person button on a card. A ticket can have several assignees. You can assign the board's members and Workspace Admins. Disabled accounts can't be picked; where they are still assigned, they show struck through.</p>
  <p>Someone removed from a board stops being an assignee on its tickets (this shows in each ticket's activity).</p>

  <h3>Swimlanes: group by assignee</h3>
  <p>On the board, <strong>Group by: Assignee</strong> gives each person a row (a lane), plus an Unassigned lane. A ticket with several assignees appears in each of their lanes, marked as shared. The app remembers your choice per board, in this browser.</p>
  <p>Dragging a single-assignee ticket to another lane reassigns it. To create tickets, switch back to Group by: Status.</p>

  <h3>Watchers</h3>
  <p>Watchers get emails about a ticket's changes (see <HelpLink to="notifications">Notifications and reminders</HelpLink>). The person who created a ticket watches it, and so does everyone assigned to it. In the side panel, <strong>Watch</strong> or <strong>Unwatch</strong> for yourself, or use the watchers button to add or remove someone else.</p>
</template>
