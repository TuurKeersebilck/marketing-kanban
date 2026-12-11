# Changelog

All notable changes to this project. Versions follow `frontend/package.json`.

## Unreleased

### Added
- Backend scaffold: clean architecture layers on .NET 10, EF Core 10 and PostgreSQL, one error shape `{ code, message, errors? }`, health endpoint (#1)
- Frontend scaffold: Vue 3, TypeScript, Tailwind 4, shadcn-vue app shell with sidebar, theme switch and empty/loading/error states (#2)
- Test infrastructure: real Postgres per test via Testcontainers, API test host, authorization contract test (#3)
- CI on every pull request, Docker images, compose stack and GHCR publishing (#4)
- Repo conventions: CLAUDE.md, verify skill, this changelog (#5)
- Permission model: roles map to permissions in one table, one access service decides (401 / 404 for boards you can't see / 403), endpoints declare `[RequiresPermission]` and a filter checks the service really required it; users, boards and board members tables (#6)
- Sign in and out: encrypted HttpOnly session cookie backed by a sessions table (logout and disabling a user end sessions at once), login rate-limited per IP and per email, first Workspace Admin from `ADMIN_EMAIL`/`ADMIN_PASSWORD`, login page, route guards and sign-out in the profile menu (#7)
- Email outbox: mail is queued in the same transaction as its cause, sent by a background worker over SMTP (TLS required) with retries and backoff, deduplicated by key; "Send test email" in Settings for admins (#8)
- Invites and password reset: admins invite anyone, board admins invite to their own board with a role; an existing account is added to the board directly. Accept page to choose a name and password, forgot/reset password pages. Tokens are single-use, hashed, and travel in the link's fragment; a reset signs out every device. New required setting `APP_URL` (#9)
- User management in Settings → Users: list everyone with their workspace role, boards and status, invite by email, change workspace roles inline, disable and enable. Disabling ends every session; mail to a disabled account is never sent, also when it was queued earlier. The last active Workspace Admin can't be demoted or disabled (#10)
- Workspace settings: name, timezone (searchable list) and logo in Settings → General for admins. Sidebar, sign-in page and every email show the name and logo. The logo is a PNG, JPEG or WebP up to 2 MB, checked by its bytes and stored in the database (#11)
- Boards: create from the sidebar (name plus a suggested prefix), board page with its columns, board settings to rename and change the prefix until the first ticket, archive and restore (Workspace Admins) with an Archived list in the sidebar. New boards get the default columns and their creator as Board Admin. Members only ever see their own boards (#12)
- Board members: Board settings → Members lists who is on the board; Board Admins add people by exact email (existing accounts are added, others invited), change roles and remove people. A board keeps at least one Board Admin unless a Workspace Admin takes the last one away. User lookups only return people who share a board with you (#13)
- Columns: Board settings → Columns to add, rename, reorder (up and down), recategorise (To do, In progress, Done) and delete columns. The Backlog column stays first and fixed, and a board keeps at least one Done column. Positions are computed by the server (#14)
- Toasts are now styled and float at the bottom right: the vue-sonner stylesheet was never imported, so every toast rendered unstyled below the page (#13)
- Tickets (API): create in any column with keys like `MKT-001` from a per-board counter (numbers never reused, also after a delete), edit title, due date and priority with a conflict check against stale edits, archive and restore, delete. Every change is recorded as activity. Columns with tickets can't be deleted, and a column that becomes Done completes its tickets (#15)
- Tickets on the board: cards per column, "+ Add" at the bottom of a column (title, Enter, and the box stays open for the next one), and a side panel with its own link (`/b/MKT/MKT-012`) to edit the title, due date and priority in place, archive, restore and delete with a confirm. A change someone else saved first reloads the ticket instead of overwriting it (#16)
- Drag-and-drop on the board: reorder within a column and move between columns; the drop shows at once and rolls back if the server refuses. Moving into a Done column completes the ticket, moving out reopens it, and the move is logged. Cards mark overdue dates red and due-soon dates (today or tomorrow, workspace time) amber, and show the priority as an icon. Coming back to the tab reloads the tickets (#17)
- Backlog tab (`/b/MKT/backlog`): the board's backlog as a list with key, title, due date and priority, reordered by a drag handle, "+ Add" for new ideas and "Move to board" (bottom of the first Unstarted column). The ticket panel's status is now a column picker, which is also the way back to the backlog (#18)
- Assignees and swimlanes: assign people from the ticket panel or a quick picker on the card (board members and Workspace Admins; disabled users are kept but marked). Group the board by status or by assignee, remembered per board in your browser: one lane per person plus Unassigned, a shared ticket shows in each of its lanes with a marker, and dragging a single-assignee ticket to another lane reassigns it. Leaving a board removes your assignments there, logged on each ticket (#19)
- Labels: Board Admins manage a board's labels in Board settings → Labels (name, unique on the board ignoring case, and one of ten colours). Everyone on the board puts them on tickets from the side panel; they show as chips on cards and backlog rows. Deleting a label takes it off every ticket (#20)
- Ticket description: rich text in the side panel (headings, bold, italic, code, lists, checklists, links) that saves itself a second after you stop typing. The server cleans it against an allowlist before storing it. When someone else changed other fields of the ticket meanwhile, the panel keeps both instead of reloading (#21)
- Attachments: add files up to 25 MB to a ticket from the side panel (button or drop), with thumbnails for images, download and delete. Images pasted or dropped into the description are uploaded and shown inline. Files live on the `attachments` volume and survive restarts and updates; a daily sweep removes unused pasted images and leftover files (#22)
- Fixed: the side panel showed "None" under an editable description (#21)
- Board filters: Assigned to me, assignee, unassigned, label, priority and due (overdue, this week, no date) on the board and the Backlog tab, in both groupings. They live in the address, so a filtered board can be shared, and Clear removes them all (#23)
- Archived tab on every board: archived tickets, most recently archived first, open read-only, restore to the bottom of their column, delete with a confirm (#24)
- Comments on tickets: write in the side panel with a small rich-text editor (Ctrl + Enter posts), newest first. Authors edit and delete their own, Board Admins delete any after a confirm. Kept on archived tickets (read-only), removed with the ticket, cleaned by the server before storing (#25)
- Activity in the ticket panel: comments and changes in one timeline, newest first ("Anna moved this from To Do to In Progress"), with long runs of changes folded (#26)
- Watchers: a ticket's creator and assignees watch it automatically; Watch/Unwatch and a picker in the side panel let anyone on the board change who watches. Leaving a board stops your watches there. Existing tickets got their creators and assignees as watchers (#27)

### Security
- Only Workspace Admins can change a board's prefix (Board Admins can still rename it): a Board Admin could otherwise find out which prefixes boards they can't see use from the "prefix taken" answer
- Changing API requests must carry `X-Requested-With` (`403 CSRF_CHECK_FAILED` otherwise), so CSRF protection no longer rests on SameSite alone, which doesn't cover sibling subdomains (full security review)
- Pin System.Text.Json 11.0.1 (GHSA-jhxf-6qff-p2jg in 11.0.0) (#4)
