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
  <p>"On an archived board" shows what still works on a board that is archived, for whoever may do it otherwise: the board is read-only until a Workspace Admin restores it. "n/a" marks things that aren't about one board.</p>

  <h3>Inviting people</h3>
  <ul>
    <li>There is no public sign-up: people join by invitation.</li>
    <li>Workspace Admins invite in <strong>Settings → Users</strong>. Board Admins add people to their board in <strong>Board settings → Members</strong> by email address: someone with an account is added at once, anyone else gets an invite email.</li>
    <li>An invite link works once and for 7 days. Inviting the same address again sends a new link.</li>
    <li>A board always keeps at least one Board Admin, and the workspace at least one Workspace Admin.</li>
    <li>A disabled user can't sign in and gets no email, but stays visible on their old tickets. Enabling them restores everything.</li>
  </ul>

  <h3>Your account</h3>
  <p>In <RouterLink to="/settings/account">Settings → Profile</RouterLink> you change your name, your profile picture and your password. Your picture is shown instead of your initials on cards, tickets and comments; the middle square of the image is used, and removing it brings the initials back. A new password needs your current one, and signs you out on every other device. The eye button in a password field shows what you typed. Forgot it? Sign out and use "Forgot password" on the sign-in page. Your email address is how you sign in and can't be changed in the app.</p>
</template>
