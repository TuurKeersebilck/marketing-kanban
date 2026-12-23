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
    <li>Who still has to accept is listed above the people in <strong>Settings → Users</strong>, with the time left. There you change the role and boards, send the invitation again (also when it expired), or withdraw it. Board Admins see the invitations for their own board under its members.</li>
    <li>A board always keeps at least one Board Admin, and the workspace at least one Workspace Admin.</li>
    <li>A disabled user can't sign in and gets no email, but stays visible on their old tickets. Enabling them restores everything.</li>
  </ul>

  <h3>Your account</h3>
  <p>In <RouterLink to="/settings/account">Settings → Profile</RouterLink> you change your name and your profile picture. Your picture is shown instead of your initials on cards, tickets and comments; the middle square of the image is used, and removing it brings the initials back. Your email address can't be changed in the app.</p>

  <h3>Signing in</h3>
  <p>Your workspace uses either passwords or Google, the same for everyone. The sign-in page shows which one.</p>
  <ul>
    <li><strong>With a password:</strong> you choose it when you accept your invitation, and change it in Settings → Profile with your current one. That signs you out on every other device. The eye button in a password field shows what you typed. Forgot it? Use "Forgot password?" on the sign-in page.</li>
    <li><strong>With Google:</strong> choose "Continue with Google" and pick the account with the address you were invited with. There is no password here.</li>
    <li><strong>Google says you have no access, or you have a new Google account:</strong> if you already had an account here, choose "Connect your account" on the sign-in page and follow the link you get by email. Your boards and tickets stay. If you never had one, ask a Workspace Admin to invite you.</li>
  </ul>
</template>
