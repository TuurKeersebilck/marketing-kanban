<template>
  <h3>Emails about changes</h3>
  <p>You get an email when:</p>
  <ul>
    <li>someone <strong>assigns you</strong> to a ticket;</li>
    <li>a ticket you watch <strong>moves to another column</strong>, gets a <strong>new due date</strong> or a <strong>new comment</strong>.</li>
    <li>someone <strong>@mentions you</strong> in a comment, on any ticket of your boards.</li>
  </ul>
  <p>You are never told about your own changes. Changes to one ticket within five minutes come together in one email. Title and description edits, archiving and recurring tickets don't send emails.</p>

  <h3>Due-date reminders</h3>
  <p>From 07:00 (workspace time) the app reminds you of tickets assigned to you that are <strong>due tomorrow</strong>, <strong>due today</strong>, or <strong>overdue</strong> (once, for up to a week after the date). Everything due comes in one email. There are no reminders for tickets in a Done column or archived tickets. If a ticket's due date changes, you are reminded again for the new date.</p>

  <h3>Choosing what you get</h3>
  <p>In <RouterLink to="/settings/notifications">Settings → Notifications</RouterLink> set each kind of email to On, Off or Default (the workspace's setting). Reminders for tickets you only watch (not assigned) are off unless you switch them on there. Workspace Admins set the defaults for everyone on the same page.</p>
</template>
