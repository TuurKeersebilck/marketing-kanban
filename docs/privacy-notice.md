# Example privacy notice

If you run Marketing Kanban for an organization, that organization decides what happens with the data in it, so it is the one that has to tell people about it. This page helps you write that notice:

1. Check [what the app does](#what-the-app-does) and what your own server adds to it
2. Copy [the example](#the-example), replace everything between `[brackets]`, and take out what doesn't apply to you
3. Have it checked by whoever looks after privacy in your organization. This is a starting point, **not legal advice**, and which rules you have to follow depends on where you are
4. Paste it in **Settings → Workspace → General → Privacy and terms**. Copy it from the page as you see it here, not from the source: then the headings and lists come along

Look at it again when you update the app or change something on your server.

## What the app does

### What it keeps

| Data | How long |
|---|---|
| Account: name, email address, role, boards, profile picture | Until a Workspace Admin [erases it](#erasing-someone). Disabling an account keeps everything |
| Password, only as a hash, or the id of the connected Google account | As long as the account signs in that way |
| Sign-ins: when each one started and was last used | 14 days after the last use, removed at that person's next sign-in |
| Tickets, comments and files | Until someone deletes them |
| The history of a ticket or board: who changed what and when, with the old and new values, such as the names of people, labels and files | Until the ticket or the whole board is deleted. It can't be deleted on its own. Someone who is erased is called "Deleted user" in it |
| What was deleted on a board | 30 days, then it is gone for good. A Board Admin can do that earlier. The history can still name it |
| Notifications in the app | 30 days |
| Emails: the text until it is sent; address, subject and time after that | 30 days |
| Invitations: the email address, who invited them and for which boards | Until they are withdrawn, or 30 days after they expired. Accepted ones until that person is erased |
| Connected AI assistants, and what they changed | The connection until it is ended or not used for 60 days; what they changed 30 days |
| Saved filters: a name and the chosen filters, only for the person who made them | Until they delete them, they are erased, or the board is deleted for good |
| That someone has a calendar feed, and since when. The address only as a hash | Until they turn it off, their account is disabled or erased, or the way they sign in changes |
| Reports sent through an AI assistant, with the name of who sent them | Until an admin deletes them |

### Erasing someone

For someone who left and wants to be removed: disable them in **Settings → Users**, and then choose **Erase personal data** in the same menu. It can't be undone.

- **What goes:** their name (it becomes "Deleted user", also in mentions and in the history), email address, picture, password or Google connection, notifications and settings, their place on boards, and invitations and emails to their address
- **What stays:** the tickets, comments, files and reports they made, under "Deleted user"
- **What you have to look at yourself:** what people typed, such as a name in a description, a comment or a file; the logs of your server; and backups. An email that was already sent is in someone's mailbox
- History from before version 0.14.0 doesn't always say who a name belongs to. Lines with the name they have now are changed, from when their account was made. If they had another name in the app before that version, older lines can still show it
- A mention in a comment that was edited after they left, before version 0.14.0, is ordinary text by now: that name stays

### Cookies and storage in the browser

The app has no analytics, no advertising and no cookies of others.

| Name | What for | How long |
|---|---|---|
| `__Host-mk-session` (cookie) | Staying signed in | 14 days after the last visit, or until signing out |
| `__Host-mk-google-…` (cookies) | Only with Google sign-in: a safe way to Google and back | Until you are back, an hour at most |
| `sidebar_state` (cookie) | Whether the sidebar is open | 7 days |
| `theme`, `mk.ticketPanelSize`, `mk.groupBy.…` (local storage) | Light or dark, the size of the ticket panel, how a board is grouped | Until the browser's data is cleared |

### What your server adds

- **Logs:** the app's web server writes every request to its log, with the visitor's IP address, the page and the browser, except when a calendar reads someone's calendar feed: its address is secret. Keep it out of the logs of your reverse proxy too (everything under `/api/calendar/feed/`). `docker-compose.yml` keeps at most 50 MB of logs per container, the oldest go first. Your reverse proxy has logs of its own
- **Backups** hold everything that was in the app at that moment, also what was deleted since. Decide how long you keep them

### Who else can receive data

| Who | What | When |
|---|---|---|
| Your hosting company | Everything on the server | When the server isn't your own |
| Your mail service (`SMTP_HOST`) | Email addresses, and the text of the emails: names, ticket titles, comments | Always |
| A CDN such as Cloudflare | All traffic, IP addresses included. It may set cookies of its own | When one is in front of the app |
| Google | That someone signs in, and when | Only for who uses Google sign-in |
| The company behind someone's own calendar, such as Google or Microsoft | The titles and due dates of the open tickets assigned to that person | Only for who turns on their calendar feed |
| The company behind an AI assistant | The tickets the assistant reads | Only when an admin allows assistants and someone connects one |

---

## The example

## Who we are

[Organization], [address], uses this app to plan and follow up work. We are responsible for the personal data in it. Questions? Write to [privacy contact, preferably a shared address].

## What we keep, and why

- **Your account:** your name, email address, role and, if you add one, your profile picture. We need these to give you access and to show others who does what.
- **What you do in the app:** the tickets, comments and files you add, and a history of changes with your name and the time. We need these to work together.
- **Technical data:** when you signed in, and server logs with your IP address, browser and the pages you opened. We need these to keep the app secure and to solve problems.

We got your email address from you, or from the colleague or partner who invited you.

Our legal basis is [for example: our legitimate interest in organizing our work and keeping the app secure; for employees also the employment contract].

## How long we keep it

- Your account: as long as you work with us, and [period] after that. Then we erase it: what you made stays, under "Deleted user".
- Tickets, comments and files: [period, or how you decide]. After someone deletes one, it can be put back for 30 days, and then it is gone.
- The history of who changed what: as long as the ticket or board it belongs to. It can still show the name of something that was deleted.
- Notifications and the list of sent emails: 30 days.
- Server logs: [period].
- Backups: [period].

## Who else sees it

People on the same board see your name, your picture and what you add there. Our administrators can see every board.

These companies process data for us:

- [Hosting company, country]: runs the server.
- [Mail service, country]: sends our emails.
- [CDN, country]: protects the app and passes on its traffic.
- Google: only if you choose to sign in with Google.

Colleagues can add their due dates to their own calendar. The company behind that calendar then receives the titles and due dates of their tickets.

[Only if you allow AI assistants:] Colleagues can connect an AI assistant to their account. The company behind it then receives the tickets that the assistant reads.

[If a company is outside the European Economic Area: how the data is protected there.] We don't sell your data and don't use it for advertising.

## Cookies

We only use cookies the app needs: to keep you signed in, and to remember whether your sidebar is open. Your browser also remembers a few choices, such as light or dark. There are no tracking or advertising cookies. [Cookies of your CDN, if it sets any.]

## Your rights

You can ask us to see your data, correct it, delete it or hand it over to you, and you can object to how we use it. Write to [privacy contact]. You can change your name and picture yourself in Settings → Profile.

If you think we don't handle your data well, tell us. You can also complain to [your data protection authority, with a link].
