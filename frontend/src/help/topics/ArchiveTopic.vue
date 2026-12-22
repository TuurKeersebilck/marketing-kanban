<template>
  <h3>Archive or delete?</h3>
  <ul>
    <li><strong>Archive</strong> when a ticket is finished or no longer needed but may be worth looking up later. It disappears from the board and the backlog, keeps its comments, files and history, and can be restored. Archived by mistake? Click <strong>Undo</strong> on the message that appears: the ticket goes back exactly where it was.</li>
    <li><strong>Delete</strong> only when a ticket should never have existed (a duplicate, a mistake). It is permanent: comments, history and files go with it. The app asks first. Its number isn't reused.</li>
  </ul>
  <p>Archive from the side panel, or without opening the ticket: the <strong>⋯</strong> button on a card or backlog row (it appears when you point at it; right-click works too) has <strong>Archive</strong>.</p>

  <h3>Archived tickets</h3>
  <p>The board's <strong>Archived</strong> tab lists its archived tickets, most recently archived first, 100 at a time (<strong>Show older</strong> loads more). An archived ticket opens read-only. <strong>Restore</strong> puts it back at the bottom of its column (its message has an Undo too). To find an old one quickly, use the search (<kbd>Ctrl</kbd> + <kbd>K</kbd>).</p>

  <h3>Auto-archive</h3>
  <p>In <strong>Board settings</strong> a board can archive its Done tickets automatically, a chosen number of days (1 to 365) after they were done. It is off by default. The settings show how many tickets it would archive now. Auto-archived tickets are ordinary archived tickets: restore them like any other.</p>

  <h3>Archived boards</h3>
  <p>A Workspace Admin can archive a whole board. It moves to "Archived" in the sidebar and becomes read-only for everyone until a Workspace Admin restores it: no new tickets, changes or comments, and its recurring tickets and reminders stop.</p>
  <p>An archived board can also be <strong>deleted for good</strong>, by a Workspace Admin, in its <strong>Board settings</strong>. You type the board's name to confirm. Everything on it goes with it: tickets, comments, files, history, labels, recurring tickets and open invites. This can't be undone, so archive first and delete only what nobody needs any more. The people stay.</p>
</template>
