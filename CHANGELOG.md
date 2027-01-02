# Changelog

All notable changes to this project. Versions follow `frontend/package.json`.

## 0.16.0 (2027-01-02)

### Added
- **A subtitle under the board's title**: say what the board is for, or link to the plan or a shared folder. Board Admins type it in Board settings → General; addresses that start with `https://` or `www.` become links (#291)
- **AI assistants can do more with a ticket**: archive, restore and duplicate it, put the board's labels on it or take them off, change the reporter, fill in the board's own fields, change a comment you wrote, and watch a ticket for you. They still can't delete anything. An assistant that may already make changes can do this right away, without connecting again; to stop that, disconnect it and choose **Only read** (#284)

### Changed
- AI assistants find the right help page sooner: the list of topics now names the sections in each, so "can I create templates, and where?" leads straight to the answer (#283)
- Help explains more: creating a board, opening its settings, leaving a board, light and dark mode, signing out, the workspace's name, logo and timezone, and sending a test email (#283)
- **Activity is in Board settings** and no longer a tab on the board: only Board Admins see it, and they rarely need it. Its address is the same, so a bookmark still works (#287)

### Fixed
- Help said the notification defaults for everyone are on the same page as your own. They are in Settings → Workspace → Notifications (#283)
- **Links in a description open with a click**, in a new tab. A click only put the cursor in them. The same goes for templates, recurring tickets and a comment you are writing (#286)
- An address at the very end of a comment or description becomes a link too. It stayed plain text when you posted or clicked away without a space behind it (#286)
- A link whose text is its address keeps up when you change that text. It kept opening the old address, and text typed right behind it became part of the link (#286)

### Upgrade notes
- **Before you update: make a backup of the database and the files**, as always (README, "Back up and go back"). The update adds a field to the database

## 0.15.0 (2027-01-02)

### Added
- **Saved filters**: turn on filters on a board, choose **Save** in the filter bar and give them a name, such as "My urgent tickets". One click under **Saved** turns them on again, on any device. Save under the same name to change one, and rename or delete them in the same menu. They are only yours, at most 20 per board; to share filters, send the address of the page as before (#261)
- **Your due dates in your own calendar**: turn on **Calendar feed** in your settings, and add the address it gives to Google Calendar, Outlook, Apple Calendar or another one. It follows My tasks: a changed due date moves the event, and a ticket that is done or no longer yours goes away. Your calendar gets only titles and dates, and decides itself when it looks for changes, which can take a day. You see the address once, can replace it or turn the feed off, and a new password turns it off too (#260)
- **Import a board from Trello**: at the bottom of **Create board**. Choose the file from Trello's "Export as JSON", check what comes along, and get a new board with its columns, tickets, labels, due dates, checklists and comments in the same order. You say what each list is for and who the people are here; they become members of the board and get the usual email about that, and nobody hears about each ticket. Reminders about due dates do start, as for any ticket. Files don't come along, because Trello doesn't export them: their names are in the descriptions (#255)
- **A board as a list, and several tickets at once**: choose **List** next to the tabs of a board to see its tickets as lines under their column. Tick tickets there or on the Backlog tab, one by one, a range with Shift or a whole column, and move them, assign someone, add a label, set the priority or due date, or archive them together. Moving and archiving have Undo. At most 100 at a time; the people who follow them get one email (#257)
- **Calendar**: a new tab on each board, and **Calendar** in the sidebar with all your boards together, show tickets on their due date, by month or by week. Drag a ticket to another day to change its due date, with Undo. Done and backlog tickets are on it too, overdue ones are red, and the filters work as on the board. On a phone it is a list per day (#256)
- **Duplicate a ticket**: in the ⋯ menu of a card or backlog row, and in the opened ticket. The copy comes right below the original, with its description and images, priority, labels, own fields and assignees; its checklists start unticked. Due date, comments, files and watchers aren't copied. A copy of a done or archived ticket goes to the first To do column (#258)
- **Search in comments**: the search window (Ctrl+K), the search box on a board and AI assistants also find tickets by what was said in a comment. The window shows the text around it, marked as a comment, after the tickets with the words in their title or description (#259)

### Changed
- **One email for changes to several tickets**: what happens within five minutes now comes in one email per person, with each ticket and its changes under each other. Moving three tickets to Done sent every watcher three emails. A ticket you are mentioned on keeps an email of its own, so a question to you doesn't get lost in a list. The bell and the due-date reminders stay as they were (#262)
- With a lot of comments the first start takes a little longer: about fifteen seconds for 100,000 comments on a Raspberry Pi 5 (#259)
- The search window shows the text around a match on lines of its own. Next to the name of the board the match itself often fell off (#259)

### Fixed
- **A new password really ends everything**: someone who signed in with the old password, or approved an AI assistant, at the very moment you changed or reset it could stay signed in or connected. The same goes for connecting Google and for disabling an account (#277)
- **The device you change your password on gets a new session too**, so a copy of its old one stops working like on your other devices. You stay signed in there, also in other tabs (#279)
- Typing in the list of timezones (Settings → Workspace → General) finds them right away. The chosen timezone was already in the search box, so nothing was found until you cleared it (#273)
- **A board with many cards opens at once**: a column shows its first 20 cards, and more as you scroll. All cards were drawn together, so a board with 400 cards froze the browser for two seconds, and one whose Done column was never archived for much longer (14 seconds with 3,300 cards on a Raspberry Pi 5). Counts, filters, search and dragging work on the whole column as before. The find of your browser (Ctrl+F) only sees the cards that are shown: use the board's search box (#269)
- Enter right after typing in the search window (Ctrl+K) opens the first result, also when you press it before the results are there. Nothing happened then, or a result of the text before opened (#259)
- An update that needs more than 30 seconds for one step in the database, with a lot of data, no longer gives up and fails the same way at every start (#259)
- The security alerts on `glob`, `minimatch`, `js-beautify` and `ws` are gone. None of them was in the app itself: it is the same, file for file, before and after. The npm overrides from #133 aren't needed any more

### Upgrade notes
- **Before you update: make a backup of the database and the files**, as always (README, "Back up and go back"). The update changes the database
- Reload tabs that are open during the update. One that stays open for two weeks without reloading asks you to sign in again, once (#279)
- **Change your reverse proxy before you update**, so the addresses of calendar feeds stay out of its log: whoever has such an address can read the feed. The [README](README.md#behind-your-reverse-proxy) has the lines for nginx and Caddy (#260)

## 0.14.0 (2026-12-29)

### Added
- **Privacy notice and terms of use**: a Workspace Admin writes or pastes them in Settings → Workspace → General. Each gets its own page, `/privacy` and `/terms`, that anyone can read without an account, linked from the sign-in, invitation and password pages, the profile menu and the invitation email. Without a text nobody sees anything about it. `docs/privacy-notice.md` has an example to fill in, with what the app keeps and for how long (#239)
- **Erase the personal data of someone who left**: a Workspace Admin finds it in Settings → Users, in the menu of someone who is disabled. Their name becomes "Deleted user" everywhere, also in mentions and in the history, and their email address, picture, way to sign in, notifications and settings go. They are taken off their boards and tickets; the tickets, comments and files they made stay. It can't be undone, and the same email address can be invited again as a new person. A backup still has them: see "Back up and go back" in the README (#240)
- **The licences of what we use come along**: both images have a `licences.txt` with the name, version and licence of every package and font in them. Help links to the one of the app, next to the version. The build makes them, and fails when a package has no licence or one we don't accept (#241)

### Changed
- **Before you update: make a backup of the database and the files**, as always (README, "Back up and go back"). The update changes the database, and removes open invitations that expired more than 30 days ago
- Someone who left stays a mention in a comment that is edited later. It became ordinary text, which erasing them couldn't find (#240)
- Invitations that nobody accepted are removed 30 days after they expired. They stayed forever, with the email address of someone who may never have used the app (#240)
- The PDF preview no longer comes with the Liberation Sans fonts, the only part of the app itself under the GPL. A PDF that names Arial or Helvetica without containing it can look a little different on a device that has neither (#245)

## 0.13.0 (2026-12-27)

### Added
- **Restore what was deleted**: a deleted ticket, comment, file, label, field, recurring ticket or description template stays for 30 days. Board Admins find it in the board's new **Activity** tab: who deleted it, when, and how long it still stays. **Restore** puts it back as it was, a ticket with its comments, files, people and number. **Delete for good** removes it right away (#231)
- **The Activity tab shows everything that happened on the board**, for Board Admins: who did what and when, with the old and the new value and a link to the ticket. Look for a person, a ticket or a kind of change, or show only deletions. New is that changes to the board itself are written down too: columns, labels, fields, description templates, recurring tickets, members and their roles, and the board's settings. Those start with this version; the history of tickets is there from the beginning (#232)

### Changed
- **Before you update: make a backup of the database and the files.** It is the only way back: on the updated database an older version can't create, change, move or comment on tickets, and shows again what was deleted in the meantime. The README has the commands now, see "Back up and go back" (#231, #232)
- Files of deleted tickets, and deleted files, take up disk space until those 30 days are over. The backend removes them every hour; `DELETED_CLEANUP_WORKER_ENABLED=false` stops that (#231)
- With a lot of history the first start takes a little longer: about ten seconds for 200,000 changes on a Raspberry Pi 5 (#232)
- Disabling someone in Settings → Users shows which invitations they sent still work, with the choice to withdraw them too. Without that choice they keep working, as before (#233)

### Fixed
- The help page about descriptions had a link that went nowhere (#231)
- A long file name without spaces pushed the buttons of the question before deleting it off the screen

### Security
- Changing your password also ends a link you asked for by email earlier, to reset the password or to connect Google. It kept working until its hour was over (#233)
- The text of an email is removed from the database once it is sent, with the invitation or password link in it. Only the address, subject and time stay for 30 days. The update clears what was sent before; a backup from before the update still has it, and the links in there stop working after 7 days at most (#233)

## 0.12.0 (2026-12-23)

### Added
- **Sign in with Google**, next to email and password: with `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` set, invitations and the sign-in page also offer "Continue with Google". Everyone uses what suits them, so people without a Google account still get in. Still invite-only: a Google account without an invitation is refused. An account has one way in at a time, and people change it in Settings → Profile, through a link by email. Step by step in `docs/google-sign-in.md` (#200, #214)
- **Invite someone with their role and boards already set** in Settings → Users: one email, and everything is ready when they accept (#190)
- **Open invitations** are listed in Settings → Users, with the time left: change what they give, send again, or withdraw. Board Admins see those for their own board in Board settings → Members (#199)
- **Reporter** on a ticket: who asked for the work, next to who does it. It is the creator until someone changes it, also for existing tickets. AI assistants see it too (#194)
- **Fields** in Board settings: put a ticket's properties in your own order and hide the ones the team doesn't use. A ticket with something in a hidden field says so (#196)
- **Fields of your own**: add text, number, date, dropdown and checkbox fields to a board's tickets, like a budget or a channel. AI assistants can read them (#197)
- **Description templates**: Board Admins save the texts a team starts from, like the headings of a newsletter, and an empty description offers them with one click (#192)
- **Feedback**: tell your connected AI assistant what goes wrong in the app or what you miss. It asks what is needed to make it clear and sends it to the Workspace Admins, who find it in Settings → Workspace → Feedback (#198)

### Changed
- **Before you update a server behind Cloudflare or another CDN: put `TRUSTED_PROXY_HOPS=3` in its `.env`.** How many proxies stand in front of the app is a setting now, and 2 (your reverse proxy and the app's own nginx) when you leave it out. See "Behind your reverse proxy" in the README (#215)
- A ticket opens at two thirds of the window, with a button for full screen that is remembered. When there is room, its properties sit on the right of the description, and the description box starts taller (#191)
- Watchers moved from the ticket's properties to an eye at the top: click it to watch, click the people next to it to see everyone and add or remove someone (#195)
- There is one open invitation per person. An invitation from another board adds that board to it and sends a new link; existing open invitations are merged when you update: only the newest link each person got keeps working (#190)

### Fixed
- A Workspace Admin who is made a Member is no longer assigned to tickets on boards they can't open, nor to recurring tickets there. Open boards show at once who can be assigned after such a change (#221)
- Text from an AI assistant with signs like `<Enter>` or `<jan@example.com>` arrives as it was written; that part used to disappear, and the line breaks with it (#220)
- Someone who is added to a board while the app is open can follow a link to it right away, instead of "Board not found" until a reload; the sidebar is up to date again when you come back to the tab. People who have that board open can assign them at once (#219)
- After an update, a tab that was still open loads the new version when a page needs it, where a click used to do nothing. A ticket's text editor that can't be loaded says so. And a file that wasn't found during the update is no longer remembered for a year (#218)
- Deleting a ticket no longer breaks the images in tickets and recurring tickets that copied its description (#217)
- A deleted comment disappears from the bell, and from emails that still have to go out. After an edit, both show the new text, and someone who is no longer mentioned in it isn't told anymore (#216)
- On a server without a CDN in front, someone could get around the limit on sign-in attempts per address by making up addresses. The limit per email address did hold (#215)
- Adding a link to the description of a recurring ticket saved the ticket and closed the window (#192)
- Typing a due date saved every step of it: no date, other days and the year 0002, each with a line in the history. It saves once now, after the typing, and says so when a date isn't whole
- A ticket that is open while someone else changes the board (a column, a label, a member) keeps what you are typing in it
- The settings pages for the workspace and AI assistants showed their title twice
- Every page gave an error in the browser's console about a font the app's own security policy refused

## 0.11.0 (2026-12-22)

### Added
- A connected AI assistant can answer questions about the app: it reads the help pages, and sees what you may do in the workspace and on a board, and who can do the rest (#179)

### Changed
- After a password change or reset, the confirmation says when connected AI assistants were disconnected too, and where to connect them again. Before, only the assistant asked to reconnect, without saying why (#178)
- Opening a board is smoother: one you opened before shows its cards at once and refreshes in the background, and a new one no longer flashes empty columns before its cards arrive (#181)
- Empty pages and lists ("The backlog is empty", "No recurring tickets yet", "No archived tickets" and the others) show their message in the middle of the space instead of at the top (#180)

### Fixed
- An archived board shows the Board settings button to Workspace Admins, so they can get to Delete board (#186)

## 0.10.0 (2026-12-22)

### Changed
- **Settings** are split into **Your account** (Profile, Notifications, AI assistants) and **Workspace** (General, Users, Notifications, AI assistants), in a menu on the left, or a dropdown on a phone. Your own notification choices and the defaults for everyone are on separate pages now; the test email moved to Workspace → Notifications. Old links keep working (#164)
- Pages and their content fade in and rise a few pixels (180 ms) instead of popping in: Home, My tasks, settings, archived boards, board settings and each Help topic; the board only fades. Only opacity and position, so nothing gets slower; off for people who ask their system for reduced motion (#168)
- Faster pages: a page's code and data load at the same time as the sign-in check instead of after it, the main pages' code loads in the background, and Home and My tasks show what they showed last time at once while a fresh copy loads. Home no longer loads its data twice on a fresh load. Measured with 70 ms per request: My tasks 522 to 388 ms, clicking to Home 224 to 132 ms, back to a page you just saw about 55 to 75 ms (#166)
- Lists animate when something is added, leaves or moves: a ticket set to Done on My tasks fades out and the rest close up, new comments and notifications fade in (AutoAnimate, 200 ms; off for people who ask their system for reduced motion) (#174)

### Added
- **Delete an archived board for good**: Workspace Admins, in the archived board's settings, after typing its name. Everything on it goes with it (tickets, comments, files, history, labels, recurring tickets, invites); people stay. Only archived boards, so archiving stays the step you can undo (#172)
- The version this installation runs, at the bottom of the profile menu and on the Help page. Images built in CI add the commit (`0.9.0 · 57db927`), because a rebuild of `main` without a version bump keeps the number (#167)
- Workspace admins see whose AI assistant is connected, and can disconnect one, under Settings → Workspace → AI assistants. What an assistant did stays visible only to its owner (#164)
- `scripts/demo-seed.sql` and `scripts/demo-remove.sql`: demo people, boards and tickets for a test installation (#163)

## 0.9.0 (2026-12-21)

### Added
- **Add to calendar** next to a ticket's due date: opens Google Calendar or Outlook with an all-day event filled in, or downloads an `.ics` file for Apple Calendar and other apps. A one-time copy: a due date changed later doesn't move the event. Nothing to set up on the server (#155)
- **AI assistants**: connect Claude, or another assistant that supports MCP, to your own account and let it read and update tickets as you (#156)
  - Off until a workspace admin allows it under Settings → General. No server setup
  - Everyone connects their own account from Settings → Account, and chooses **Only read** or **Read and make changes** on a page in the app. Assistants see only what their user sees, and can't delete or archive anything
  - Settings → Account shows when each one was last used, its latest changes, and its errors with the reason. Disconnecting works at once, and a new password disconnects all of them

### Fixed
- Text sent from outside can no longer fake a line in the server log with a line break
- A card you just archived, moved or deleted no longer comes back for a moment when the board was reloading at the same time (#147)

### Upgrade notes
- One migration (two new tables and a column); it runs when the backend starts. No `.env` changes. Deploy the backend with the frontend
- A reverse proxy in front of the app must pass `/.well-known/oauth-*` on to it, like every other path. Only matters when AI assistants are switched on

## 0.8.0 (2026-12-14)

### Changed
- A new look for the whole app (#151):
  - **Colours and type:** cool paper backgrounds with a faint lilac tint, deep ink text and one lilac accent that marks what is active, selected or yours. New fonts, bundled with the app: Bricolage Grotesque for headings, Instrument Sans for text, JetBrains Mono for ticket keys. The app now has a favicon
  - **Navigation:** the content sits in a panel beside the sidebar, the sidebar has a Home link, and each board has its own coloured monogram. People's initials get a stable colour of their own
  - **Board:** columns are tinted lanes with a status mark (a small square: outline, half filled, filled with a check) next to their name. Cards put the title first. Active filters are marked. The board's settings button reads **Board settings**. An empty column is one **+ Add ticket** box. The ⋯ menu on a column header appears when you point at the column (always on phones)
  - **Ticket panel:** wider, with the title in large type, the status as a pill and calmer properties. The description has the same box as the comment field. Attachments show as tiles. Delete is less prominent
  - **Home:** a greeting, the numbers that need you, and board cards with a progress bar
  - **Other screens:** the sign-in pages are a split screen with the workspace name. Settings pages share one layout, help reads like documentation, and the dialogs and menus are restyled
  - **Accessibility:** focus outlines and muted text meet WCAG AA contrast

### Fixed
- Settings → Users and a board's members show profile pictures, not only initials (#151)
### Upgrade notes
- No migration and no `.env` changes. The API adds a profile picture link to the user list and board members, so deploy the backend with the frontend

## 0.7.0 (2026-12-13)

### Added
- Quick actions without opening the ticket: the ⋯ button on a card (it appears when you point at the card, always on phones), or a right-click on the card, has **Move to backlog** and **Archive**. Backlog rows have the same menu with **Archive**. Both messages have Undo (#145)

### Fixed
- Buttons show the hand pointer again (Tailwind 4 had made it the plain arrow) (#143)
- Everything you can click shows the hand pointer, menu items and list options included. Backlog drag handles and column headers show an open hand, and the closed hand stays on during the whole drag of a card, row or column. The card you drag now follows the pointer as a solid copy instead of the browser's faded image (#143)

### Upgrade notes
- Frontend only: no migration and no `.env` changes

## 0.6.1 (2026-12-13)

### Added
- Profile pictures: add, change or remove yours in Settings → Account. It replaces your initials on cards, backlog rows, swimlanes, the ticket panel, comments, recurring tasks and the sidebar; without one, the initials stay. The browser crops the middle square and scales it down before upload (#139)

### Upgrade notes
- Has a database migration (`ProfilePictures`: two columns on `Users` with defaults, one new table `UserAvatars`). It runs on backend start (`MIGRATE_ON_STARTUP`); nothing is dropped. Take a database dump first: going back to 0.5.0 afterwards needs it. No `.env` changes. Version 0.6.0 was skipped

## 0.5.0 (2026-12-13)

### Added
- Preview attachments without downloading them: click a file's name in a ticket to open it in a window over the panel. Images, PDFs (page by page, also on phones), text files (TXT, CSV, Markdown, JSON) and video or audio open there; the arrows or the left/right keys go to the ticket's other files. Word, Excel, PowerPoint and other types still download (#135)

### Security
- The preview never opens a file as a page of the app: text shows as text, video and audio play with a type from a fixed list, PDFs are drawn as pictures by pdf.js 6.5 (older 5.x and 6.x versions have a known flaw that lets a malicious PDF run scripts). The Content Security Policy only gained `media-src blob:` for the player (#135)
- The four Dependabot alerts on `glob` and `minimatch` (test tooling only, never in an image) are gone: patched versions are forced with npm overrides (#133)

## 0.4.1 (2026-12-13)

Fixes from a full code and security review of 0.4.0 (#129). The security review found nothing high or medium.

### Security
- An open tab stops receiving live board updates once its session ends: logging out, a password reset or change, or a disabled account closes the live connections of those sessions at once, and a sweep every 5 minutes closes those of expired sessions. Before, a tab left open (say on a lost laptop) kept receiving cards until it was closed
- Forgot password takes at least 600 ms whether or not the email has an account, so the response time doesn't tell
- An upload declared as an image is checked by its first bytes: not an image after all, it is refused in the description and kept as a plain download otherwise
- The description's inline image path must end exactly at the attachment id

### Fixed
- Changing a workspace role to a number that isn't a role is refused instead of saved
- Commenting on or assigning a ticket someone deletes at that moment gives "ticket not found" instead of a server error
- A password reset lifts the "too many attempts" block on signing in
- A cancelled upload no longer deletes the file of an attachment that was saved anyway
- Help Ask: "dragging" and "dragged" find the drag help, and Enter in an empty box does nothing

## 0.4.0 (2026-12-12)

### Added
- Ask a question at the top of Help: type a question and get the parts of the help pages that answer it, each linking to its section. It works in the browser, without AI or a server (#125)

### Changed
- Cards and backlog rows show the priority word (Low, Medium, High, Urgent) next to its icon, instead of only a hover hint (#118)
- Search engines and AI crawlers are asked to stay out: `/robots.txt` disallows everything and pages carry a robots meta tag, next to the `X-Robots-Tag` header nginx already sent (#119)

### Fixed
- Dragging a card to another column works with the pointer anywhere over that column (its header, Add, padding or the empty space below the cards), not only over its cards (#117)
- A long column scrolls inside itself instead of growing the whole page, so the column headers, filters and the board's sideways scrollbar stay in view (#123)

## 0.3.0 (2026-12-12)

### Added
- Show password: an eye button in every password field (sign in, accept invite, reset password, Settings → Account) shows what you typed (#113)
- MIT license, like TimeManagement; the repository is public since 2026-12-12

### Fixed
- `.env.example` warns that Docker Compose rewrites values containing `$` (also in double quotes) or an unquoted ` #`, so a password with `$` silently became a different one; single quotes keep a value exactly

## 0.2.0 (2026-12-12)

### Added
- Columns from the board itself: Board Admins get a menu on each column header (rename, category, move left or right, delete), "+ Add column" after the last column and drag on the header to reorder, with the same rules as Board settings (#91)
- Copy link in the ticket panel header: copies the ticket's full address for Slack or Teams, and shows it to copy by hand where the browser won't (#93)
- Create labels from the label picker: type to find a label, or type a new name and choose Create label; anyone on the board may (new `LabelCreate` permission), the colour is picked automatically, and Board Admins still rename, recolour and delete labels in Board settings (#92)
- @mentions in comments: type @ and a name to mention someone on the board; they get a "mentioned you" email (a new setting, on by default) whether or not they watch the ticket, instead of the "commented" one. Editing a comment notifies only people newly mentioned (#94)
- A bell at the top right with every notification about your tickets (changes, comments, mentions, assignments and reminders), live, with an unread count. Click one to open the ticket; "Mark all as read" clears them. Settings → Notifications now chooses what is also emailed; emails work as before. Notifications are kept for 30 days (#95)

### Changed
- The server needs only `docker-compose.yml` and `.env`: the image builds moved to `docker-compose.override.yml` (loaded automatically for local builds), so `docker compose pull && docker compose up -d` updates a server without the source code
- `.env.example` (Docker) and `backend/src/MarketingKanban.Api/.env.template` (local) list every setting you can change, with its default and which ones must run in one instance only; new ones are `SMTP_SECURITY`, `BOOTSTRAP_ADMIN` and `INBOX_CLEANUP_WORKER_ENABLED`

## 0.1.0 (2026-12-12)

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
- Notification preferences: Settings → Notifications (also in the profile menu) lets everyone choose per event (assigned to you, status changes, due date changes, new comments) between the default, on and off; Workspace Admins set the defaults on the same page (#29)
- Email notifications for watchers: status changes, due date changes and new comments, plus "assigned you" for a new assignee. Changes to a ticket within 5 minutes arrive as one email, never to the person who made them (#28)
- Recurring ticket templates: a Recurring tab per board to create, edit, pause and delete them (every day, week on chosen days, month on day N, year, or every N days/weeks/months), and Repeat in the ticket panel to start one from a ticket. Tickets are created from them by #31 (#30)
- Recurring tickets are created automatically at 06:00 workspace time on each date, due that day, with the template's content; missed days are caught up and no date is ever created twice. The timeline shows them as created by Automation (#31)
- Due-date reminders: from 07:00 workspace time, one email with what is due tomorrow, due today and overdue for tickets you're assigned to (and, if you choose, tickets you watch); each sent once per due date, never for done or archived tickets. Choose them in Settings, Notifications (#32)
- Auto-archive: a board setting archives done tickets a chosen number of days after they're done, shown in the timeline as archived by Automation; a restored ticket gets the full number of days again. The setting shows how many tickets it would archive now (#68)
- Search: a search box on the board (key, title and description, kept in the address) and a quick jump with Ctrl/Cmd+K across every board you can see (#33)
- My tasks: a page in the sidebar with your open tickets on every board, grouped by due date (overdue, today, this week, later, no date), with the status changeable in place (#34)
- Live board: changes by others (new, edited, moved and deleted tickets, columns, labels) show without a reload; an open ticket keeps what you are typing; someone removed from a board leaves it at once (#35)
- Faster boards: the ticket list loads in fewer, smaller queries, new indexes for active tickets and due-date reminders, and the Archived tab loads 100 at a time with "Show older" (#37)
- Phones: the board's tabs and filters scroll sideways on one line, columns snap one at a time, and a swipe never drags a card (#36)
- Help: Sidebar → Help explains boards, tickets, the backlog, people, labels and search, formatting and files, archive vs delete, recurring tickets, notifications and roles, with a role table checked against the permission table by a test (#65)
- Home: one card per board with its open, done and backlog counts, and links to your open tickets and the overdue ones on that board; a Create board button or a pointer to a Workspace Admin when you have no boards yet (#86)
- Account settings (Settings → Account, also in the profile menu): change your display name and your password; a password change signs out your other devices (#87)
- Card badges: cards and backlog rows show whether a ticket has a description, its checklist progress (2/5), and its number of comments and files (#88)
- Undo: the archive, restore and "Move to board" toasts have Undo for 15 seconds; Undo of an archive puts the ticket back exactly where it was. Toasts stay clickable over the ticket panel and sit above its footer while it is open (#89)
- Save status in the ticket panel: Saving…, Saved or Not saved next to the key; after a dropped connection the change stays in the field with Retry. Column and label renames confirm with a toast (#90)

### Security
- Only Workspace Admins can change a board's prefix (Board Admins can still rename it): a Board Admin could otherwise find out which prefixes boards they can't see use from the "prefix taken" answer
- Changing API requests must carry `X-Requested-With` (`403 CSRF_CHECK_FAILED` otherwise), so CSRF protection no longer rests on SameSite alone, which doesn't cover sibling subdomains (full security review)
- Pin System.Text.Json 11.0.1 (GHSA-jhxf-6qff-p2jg in 11.0.0) (#4)
