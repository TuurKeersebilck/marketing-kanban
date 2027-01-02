<script setup lang="ts">
import HelpLink from "../HelpLink.vue";
</script>

<template>
  <h3>What it is</h3>
  <p>You can connect an AI assistant, such as Claude, to your account and ask it things like "what is due this week?" or "make a ticket for the newsletter". It works as you: it sees only your boards and can do only what you can (see <HelpLink to="roles">Roles and permissions</HelpLink>). What it changes shows in the ticket's activity under your name, and others are notified as usual.</p>

  <h3>Switching it on</h3>
  <p>It is off until a Workspace Admin sets <strong>Settings → Workspace → AI assistants</strong> to On. Nothing has to be set up on the server, but the app must be reachable from the internet for assistants that run online. Switching it off stops every connection at once, and switching it on again brings them back.</p>

  <h3>Connecting an assistant</h3>
  <ul>
    <li>Copy the address under <RouterLink to="/settings/assistants">Settings → AI assistants</RouterLink>.</li>
    <li>In Claude, add a <strong>custom connector</strong> and paste the address. On a Team or Enterprise plan an owner of the Claude organisation adds it first, and then everyone connects their own account. In Claude Code: <code>claude mcp add --transport http kanban</code> followed by the address, then <code>/mcp</code> to sign in.</li>
    <li>Your browser opens this app. Check where the access goes, choose <strong>Only read</strong> or <strong>Read and make changes</strong>, and click <strong>Connect</strong>.</li>
  </ul>
  <p>To change between reading and making changes, disconnect it and connect again.</p>

  <h3>What an assistant can do</h3>
  <ul>
    <li>Read: list boards, columns, labels and people; list and search tickets; open a ticket with its comments; show your tasks.</li>
    <li>Answer questions about the app itself, such as "how do I archive a ticket?" or "why can't I delete this board?": it can read these help pages and see what you may do.</li>
    <li>With changes allowed: create, edit, move, assign, duplicate, archive and restore tickets; change the labels, the reporter and the board's own fields; add comments and change your own; watch a ticket or stop watching it, for yourself; and report a problem with the app or a wish for it.</li>
    <li>Never: delete anything, open attachments, remove other people as watchers or add them (apart from who it assigns or makes the reporter), or touch boards' settings, members or users.</li>
  </ul>

  <h3>Reporting a problem or a wish</h3>
  <p>Does something in the app not work, or do you miss something? Tell your assistant, for example "the filter on this board does nothing, report it". It first looks whether the app can already do it, then asks what is needed to make your report clear, such as what you did and what you expected, and shows you the text before sending it.</p>
  <p>The report goes to your Workspace Admins, with your name, the time and the app's version. They read it in <strong>Settings → Workspace → Feedback</strong>. You don't hear back in the app, and can't change it afterwards. You can send 10 a day. This needs a connection with <strong>Read and make changes</strong>.</p>
  <p>Workspace Admins mark a report as done, or copy it as text for whoever fixes it. The copy leaves out your name.</p>

  <h3>Privacy and safety</h3>
  <ul>
    <li>What the assistant reads is sent to the company behind it. Don't connect one if your tickets may not leave your organisation.</li>
    <li>Ticket text can come from anyone on the board and may try to mislead an assistant. Keep it asking you before it changes something. If you share boards with people outside your organisation, <strong>Only read</strong> is the safest choice: an assistant that can also write could be tricked into copying text to a board they see.</li>
    <li>Only approve a connection you started yourself, just now.</li>
  </ul>

  <h3>When something doesn't work</h3>
  <p><RouterLink to="/settings/assistants">Settings → AI assistants</RouterLink> shows when each assistant was last used, its latest changes, and its errors with the reason. <strong>Disconnect</strong> ends its access at once. Changing or resetting your password, or connecting your Google account, disconnects all of them, and a connection not used for 60 days ends by itself: connect again.</p>
</template>
