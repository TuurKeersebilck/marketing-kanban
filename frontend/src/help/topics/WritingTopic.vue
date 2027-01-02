<script setup lang="ts">
import HelpLink from "../HelpLink.vue";
</script>

<template>
  <h3>Formatting a description</h3>
  <p>The description editor in the side panel has buttons for:</p>
  <ul>
    <li><strong>Heading</strong> and <strong>Subheading</strong>, <strong>bold</strong>, <em>italic</em> and <code>code</code></li>
    <li>Bulleted and numbered lists</li>
    <li><strong>Checklists</strong>: tick items off as you go</li>
    <li><strong>Links</strong>: type or paste an address, or select text, click the link button and paste the address. Click a link to open it in a new tab. To change or remove one, click right behind it and then the link button</li>
  </ul>
  <p>The description saves a second after you stop typing, and when you click away, switch tickets or close the panel. It can be long (up to about 100,000 characters of formatted text); past that, the panel says so and saves the other fields.</p>

  <h3>Start from a template</h3>
  <p>Some tickets need the same information each time: the goal, the audience, a checklist. When the board has <strong>description templates</strong>, an empty description shows <strong>Start from:</strong> with their names. Click one to put its text in, then change it as you like. It is a copy: changing the template later doesn't change your ticket. Clicked the wrong one? <kbd>Ctrl</kbd> + <kbd>Z</kbd> (<kbd>Cmd</kbd> + <kbd>Z</kbd> on a Mac) takes it out again.</p>
  <p>Board Admins make them in <HelpLink to="boards">Board settings → Description templates</HelpLink>.</p>

  <h3>Images in a description</h3>
  <p>Paste an image or drop it into the editor, and it appears in the text. PNG, JPEG, GIF and WebP images work this way. Dropping another kind of file into the editor adds it as an attachment instead.</p>

  <h3>Comments</h3>
  <p>Write comments in the Activity section of the side panel; <kbd>Ctrl</kbd> + <kbd>Enter</kbd> (<kbd>Cmd</kbd> + <kbd>Enter</kbd> on a Mac) posts. Comments can have bold, italic, code, lists and links. Type <kbd>@</kbd> and a name to <strong>mention</strong> someone on the board: they get an email, also when they don't watch the ticket. Adding a mention when you edit a comment notifies only the people newly mentioned. You can edit your own comments (they then show "edited") and delete them; Board Admins and Workspace Admins can delete anyone's.</p>

  <h3>Attachments</h3>
  <ul>
    <li>Add files with <strong>Add file</strong> (several at once), or drop them on the Attachments section.</li>
    <li>Each file can be up to <strong>25 MB</strong>. Any type of file is allowed.</li>
    <li>Click a file's name to <strong>preview</strong> it without downloading: images, PDFs, text files (TXT, CSV, Markdown, JSON), videos and audio open in a window on top of the ticket. The arrows (or the left and right keys) go to the ticket's other files.</li>
    <li>Word, Excel and PowerPoint files, SVG images and other types download when you click them. The download button next to every file always saves it.</li>
    <li><strong>PNG, JPEG, GIF and WebP images</strong> also show a thumbnail in the list.</li>
    <li>Only people who can see the board can open its files, also through a copied link.</li>
    <li>Deleting an attachment asks first. A Board Admin can restore it for 30 days, see <HelpLink to="archive">Archive or delete</HelpLink>.</li>
  </ul>
</template>
