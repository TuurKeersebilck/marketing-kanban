<script setup lang="ts">
import RolesTable from "../RolesTable.vue";
</script>

<template>
  <h3>The roles</h3>
  <ul>
    <li><strong>Workspace Admin</strong>: can do everything, on every board, and manages users and workspace settings.</li>
    <li><strong>Workspace Member</strong>: everyone else. Sees only the boards they were added to, and has a board role on each.</li>
    <li><strong>Board Admin</strong>: runs one board: its settings, columns, labels and members, plus everything a Board Member can.</li>
    <li><strong>Board Member</strong>: works on the board's tickets.</li>
  </ul>
  <p>Someone who isn't on a board (and isn't a Workspace Admin) can't see it at all, and doesn't see who is on it. That is how outside partners work with you: they are Workspace Members on their own board only.</p>

  <h3>Who can do what</h3>
  <RolesTable />
  <p>An archived board is read-only until a Workspace Admin restores it: only the few things marked for it still work there, for whoever may do them otherwise.</p>

  <h3>Inviting people</h3>
  <ul>
    <li>There is no public sign-up: people join by invitation.</li>
    <li>Workspace Admins invite in <strong>Settings → Users</strong>, and choose there which role and which boards the person gets: everything is ready when they accept. Board Admins add people to their board in <strong>Board settings → Members</strong> by email address: someone with an account is added at once, anyone else gets an invite email.</li>
    <li>An invite link works once and for 7 days. Everyone has one invitation at a time: when someone is invited from another board too, that board is added to it, and they get a new link for everything. The older link stops working.</li>
    <li>Who still has to accept is listed above the people in <strong>Settings → Users</strong>, with the time left. There you change the role and boards, send the invitation again (also when it expired), or withdraw it. One that nobody accepted is removed 30 days after it expired. Board Admins see the invitations for their own board under its members.</li>
    <li>A board always keeps at least one Board Admin, and the workspace at least one Workspace Admin.</li>
    <li>A disabled user can't sign in and gets no email, but stays visible on their old tickets. Enabling them restores everything. Invitations they sent keep working, unless you choose to withdraw them too: you are asked when you disable them.</li>
    <li>When someone who left asks to be removed, a Workspace Admin first disables them in <strong>Settings → Users</strong>, and then chooses <strong>Erase personal data</strong>. Their name becomes "Deleted user" everywhere, also in comments and in the history, and their email address, picture and settings go. They are taken off their boards and tickets; the tickets, comments and files they made stay. What people typed themselves, such as a name in a description, isn't changed. This can't be undone.</li>
  </ul>

  <h3>The workspace's name, logo and timezone</h3>
  <p>Workspace Admins change these in <strong>Settings → Workspace → General</strong>. The name and the logo show in the sidebar, on the sign-in page and in every email. A logo is a PNG, JPEG or WebP image of at most 2 MB, and a square one looks best. The timezone decides when "today" starts for due dates, reminders and recurring tickets.</p>

  <h3>Privacy notice and terms</h3>
  <p>Your workspace can have a privacy notice (how it handles your data) and terms of use. When they are there, you find them in your profile menu at the bottom of the sidebar, under the sign-in and invitation forms, and in the invitation email. Anyone can read them, also without an account.</p>
  <p>Workspace Admins write or paste them in <strong>Settings → Workspace → General</strong>, under Privacy and terms. A text is public as soon as it is saved. Tables become a few lines per row when you paste them, and images are left out. Saving an empty text takes the page and the links to it away.</p>

  <h3>Your account</h3>
  <p>In <RouterLink to="/settings/account">Settings → Profile</RouterLink> you change your name and your profile picture. Your picture is shown instead of your initials on cards, tickets and comments; the middle square of the image is used, and removing it brings the initials back. Your email address can't be changed in the app.</p>

  <h3>Light or dark mode</h3>
  <p>Click your name at the bottom of the sidebar and choose a theme: <strong>Light</strong>, <strong>Dark</strong>, or <strong>System</strong>, which follows your device. The app remembers your choice in this browser.</p>

  <h3>Signing in</h3>
  <p>You sign in with a password, or with Google when your workspace offers it. You choose when you accept your invitation, and can change it later: your account has one of the two at a time.</p>
  <ul>
    <li><strong>With a password:</strong> you change it in Settings → Profile with your current one. That signs you out on every other device, disconnects your AI assistants and ends your calendar feed, and a link you asked for by email earlier stops working. The eye button in a password field shows what you typed. Forgot it? Use "Forgot password?" on the sign-in page.</li>
    <li><strong>With Google:</strong> choose "Continue with Google" and pick the account with the address you were invited with. If Google says the app is only for people inside an organization, use a password instead.</li>
    <li><strong>From one to the other:</strong> in Settings → Profile, ask for a link by email. "Connect Google" replaces your password, "Use a password" replaces Google. It signs you out on every other device, disconnects your AI assistants and ends your calendar feed. Your boards and tickets stay.</li>
    <li><strong>You can't get in, or you have a new Google account:</strong> "Connect Google" and "Forgot password?" on the sign-in page send the same links. If you never had an account, ask a Workspace Admin to invite you.</li>
  </ul>

  <h3>Signing out</h3>
  <p>Click your name at the bottom of the sidebar and choose <strong>Sign out</strong>. That logs you out in this browser; on your other devices you stay signed in.</p>
</template>
