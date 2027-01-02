<template>
  <h3>Archive or delete?</h3>
  <ul>
    <li><strong>Archive</strong> when a ticket is finished or no longer needed but may be worth looking up later. It disappears from the board and the backlog, keeps its comments, files and history, and can be restored. Archived by mistake? Click <strong>Undo</strong> on the message that appears: the ticket goes back exactly where it was.</li>
    <li><strong>Delete</strong> only when a ticket should never have existed (a duplicate, a mistake). It disappears for everyone, with its comments, history and files. The app asks first. Its number isn't reused. A Board Admin can still restore it for 30 days, see below.</li>
  </ul>
  <p>Archive from the side panel, or without opening the ticket: the <strong>⋯</strong> button on a card or backlog row (it appears when you point at it; right-click works too) has <strong>Archive</strong>.</p>

  <h3>Restoring something that was deleted</h3>
  <p>Deleted something by mistake? Ask a Board Admin. What anyone deletes on a board stays for <strong>30 days</strong> in the board's <strong>Activity</strong> tab, which only Board Admins and Workspace Admins see. <strong>Only deletions</strong> there shows what it was, who deleted it and when, and how long it still stays.</p>
  <ul>
    <li>This goes for tickets, comments, files, labels, the board's own fields, recurring tickets and description templates.</li>
    <li><strong>Restore</strong> puts it back as it was. A ticket has its comments, files and people again, and goes to the bottom of its column, or to the backlog if that column is gone. A label or field is back on the tickets that had it. Nobody gets old notifications again.</li>
    <li>A comment or file of a ticket that is deleted too waits: restore the ticket first.</li>
    <li>Is the name of a label, field or template in use again? Then the app asks for another one.</li>
    <li>The bin next to it <strong>deletes it for good</strong> right away, for something that should never have been there. After 30 days that happens by itself, files included. Then nobody can bring it back. The Activity tab only keeps that it happened: for a ticket its key, not what was in it.</li>
  </ul>

  <h3>Archived tickets</h3>
  <p>The board's <strong>Archived</strong> tab lists its archived tickets, most recently archived first, 100 at a time (<strong>Show older</strong> loads more). An archived ticket opens read-only. <strong>Restore</strong> puts it back at the bottom of its column (its message has an Undo too). To find an old one quickly, use the search (<kbd>Ctrl</kbd> + <kbd>K</kbd>).</p>

  <h3>Auto-archive</h3>
  <p>In <strong>Board settings</strong> a board can archive its Done tickets automatically, a chosen number of days (1 to 365) after they were done. It is off by default. The settings show how many tickets it would archive now. Auto-archived tickets are ordinary archived tickets: restore them like any other.</p>

  <h3>Archived boards</h3>
  <p>A Workspace Admin can archive a whole board, at the bottom of its Board settings. It moves to "Archived" in the sidebar and becomes read-only for everyone until a Workspace Admin opens it and chooses <strong>Restore</strong>: no new tickets, changes or comments, and its recurring tickets and reminders stop.</p>
  <p>An archived board can also be <strong>deleted for good</strong>, by a Workspace Admin, in its <strong>Board settings</strong>. You type the board's name to confirm. Everything on it goes with it: tickets, comments, files, history, labels, recurring tickets and open invites. This can't be undone, so archive first and delete only what nobody needs any more. The people stay.</p>
</template>
