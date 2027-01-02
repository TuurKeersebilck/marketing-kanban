<template>
  <h3>The bell</h3>
  <p>The bell at the top right shows every notification below, at once, with a count of the ones you haven't read. Click one to open the ticket: that marks every notification about that ticket as read. <strong>Mark all as read</strong> clears the count. The bell keeps notifications for 30 days and shows the newest 50; you only see those about boards you're still on.</p>
  <h3>Emails about changes</h3>
  <p>You get an email when:</p>
  <ul>
    <li>someone <strong>assigns you</strong> to a ticket;</li>
    <li>a ticket you watch <strong>moves to another column</strong>, gets a <strong>new due date</strong> or a <strong>new comment</strong>.</li>
    <li>someone <strong>@mentions you</strong> in a comment, on any ticket of your boards.</li>
  </ul>
  <p>You are never told about your own changes. Changes within five minutes come together in one email, also when they are about different tickets. A ticket you are mentioned on gets an email of its own, so a question to you isn't lost in a list. Title and description edits, archiving and recurring tickets don't send emails.</p>

  <h3>Due-date reminders</h3>
  <p>From 07:00 (workspace time) the app reminds you of tickets assigned to you that are <strong>due tomorrow</strong>, <strong>due today</strong>, or <strong>overdue</strong> (once, for up to a week after the date). Everything due comes in one email. There are no reminders for tickets in a Done column or archived tickets. If a ticket's due date changes, you are reminded again for the new date.</p>

  <h3>Choosing what you get</h3>
  <p>In <RouterLink to="/settings/notifications">Settings → Notifications</RouterLink> set each kind of email to On, Off or Default (the workspace's setting). This only chooses what is emailed: the bell always shows everything. Reminders for tickets you only watch (not assigned) are off unless you switch them on there, under the bell too.</p>

  <h3>For Workspace Admins: defaults and a test email</h3>
  <p>In <strong>Settings → Workspace → Notifications</strong> you choose what is emailed to everyone who hasn't chosen for themselves. Do emails not arrive? <strong>Send test email</strong> on that page sends one to yourself, to check that the app can send email.</p>
</template>
