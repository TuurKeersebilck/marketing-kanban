# Sign in with Google

By default people sign in with an email address and a password. You can switch your installation to Google instead. It is one or the other for everyone, chosen on the server.

| | Passwords (default) | Google |
|---|---|---|
| What you set in `.env` | nothing | `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` |
| Accepting an invitation | choose a name and a password | **Continue with Google** |
| Signing in | email and password | **Continue with Google** |
| Forgot how to get in | "Forgot password?" sends a link | "Connect your account" sends a link |
| Who can use it | anyone with an email address | anyone with a Google account. It doesn't have to be a Gmail address: people can [create one with their own address](https://support.google.com/accounts/answer/27441) |

Either way the app is **invite-only**. Google proves who someone is; an invitation decides whether they get in. A Google account without an invitation is refused, and no account is created.

## Before you start

- **Email must work** (`SMTP_*` in `.env`). Invitations and the first admin's link are sent by email.
- **The app needs a public address over HTTPS**, such as `https://kanban.example.com`, and `APP_URL` must be exactly that. Google refuses plain `http://`, IP addresses and internal names such as `kanban.local`. The only exception is `localhost`, for development.
- You need a Google account that will own the setup. Use one that your organization keeps, not that of someone who may leave.

## 1. Create the client at Google

Google changes these pages now and then. If a name differs, look for the closest one, or see [Google's own help](https://support.google.com/cloud/answer/15549257).

1. Open the [Google Cloud console](https://console.cloud.google.com/) and create a project, or choose an existing one.
2. Open [Google Auth Platform](https://console.cloud.google.com/auth/overview) and register the app when it asks: a name people will recognise, a support address, and a contact address.
3. For **Audience**, choose:
   - **External** if you also invite people from outside your organization, or don't use Google Workspace. An invitation is still needed to get in.
   - **Internal** if only people in your own Google Workspace organization will ever use the app. Google then refuses everyone else, also when you invited them.
4. With External, open [Audience](https://console.cloud.google.com/auth/audience) and publish the app, so that it is **In production**. The app only asks for name, email address and profile; Google doesn't require verification for that. It may ask for one before it shows your logo or app name to people, which is optional.
5. Open [Clients](https://console.cloud.google.com/auth/clients), choose **Create client**, and as type **Web application**.
6. Under **Authorized redirect URIs** add your `APP_URL` followed by `/api/auth/google/callback`:

   ```
   https://kanban.example.com/api/auth/google/callback
   ```

   It must match exactly: `https`, no capitals, no slash at the end. Leave **Authorized JavaScript origins** empty.
7. Choose **Create** and copy the **client ID** and the **client secret** right away. Google shows the secret only once.

## 2. Set it on the server

In the `.env` next to `docker-compose.yml`:

```bash
APP_URL=https://kanban.example.com
GOOGLE_CLIENT_ID=1234567890-abc.apps.googleusercontent.com
GOOGLE_CLIENT_SECRET='the secret from step 7'
```

Keep the secret in a password manager too, and never commit it. Then restart:

```bash
docker compose up -d
```

With only one of the two set the backend refuses to start and says which one is missing (`docker compose logs backend`).

## 3. Check it

1. Open the app in a private window. The sign-in page shows only **Continue with Google**.
2. Sign in with an account that has no invitation. You should see "This Google account doesn't have access". This proves that Google and the app understand each other, and that strangers stay out.
3. Now get in yourself:
   - **New installation:** see [the first admin](#the-first-admin).
   - **Existing installation:** see [switching from passwords](#switching-from-passwords-to-google).

## The first admin

With no users in the database, the backend creates a Workspace Admin at startup:

- **Passwords:** from `ADMIN_EMAIL` and `ADMIN_PASSWORD`. Sign in with those.
- **Google:** from `ADMIN_EMAIL`, which must be the address of a Google account. `ADMIN_PASSWORD` isn't used. That address gets an email with a link to connect the Google account. The link works for 7 days; **Connect your account** on the sign-in page sends a new one.

A typo in `ADMIN_EMAIL`? With Google, correct it and restart, as long as nobody has signed in yet.

Invite a second Workspace Admin soon. If the only one loses their Google account, nobody else can let them back in.

## Switching from passwords to Google

Accounts, roles, boards and tickets stay as they are. People who are signed in stay signed in.

1. Check that every account's email address is also the address of that person's Google account. An address can't be changed in the app, so invite someone under their Google address first if it differs.
2. Set up Google as above and restart.
3. Tell people: open the sign-in page, choose **Connect your account**, enter your email address, and follow the link in the email. This is needed once.

Connecting removes the old password, signs the person out on their other devices, and disconnects their AI assistants.

## Switching back to passwords

Remove both `GOOGLE_` variables and restart. People who had connected Google have no password: they choose one through **Forgot password?**. Others can use their old one. Someone who is still signed in from the Google time signs out first: changing a password in the profile asks for the current one, which they don't have. If you later switch to Google again, everyone who chose a new password connects their Google account again.

## When something goes wrong

| What you see | What to do |
|---|---|
| Google says `redirect_uri_mismatch` | The address under **Authorized redirect URIs** isn't exactly `APP_URL` + `/api/auth/google/callback`. After a change, Google can take from 5 minutes to a few hours to use it |
| Google says `org_internal`, or that the app is only for one organization | The audience is **Internal** and this person is outside your organization. Change it to External |
| Google says `invalid_client` before you can choose an account | `GOOGLE_CLIENT_ID` is wrong, or the client was deleted |
| "Signing in with Google didn't work" for everyone, after choosing an account | Look in `docker compose logs backend` for `Google sign-in failed`. `invalid_client` there means a wrong or deleted secret. Also check that the server can reach `accounts.google.com`, `oauth2.googleapis.com` and `www.googleapis.com`, and that its clock is right |
| The same, for one person | They waited more than 15 minutes at Google, or their browser blocks cookies. Try again |
| "This link is for another address" | They chose another Google account than the one invited. Choose the right one, or invite the address they do use |
| "You have an account here, but it isn't connected" | Use **Connect your account** once |
| A `502` from your own reverse proxy when coming back from Google | Its header buffer is too small. For nginx: `proxy_buffer_size 16k; proxy_buffers 8 16k;` |
| No email arrives | Check `SMTP_*`, and the log for the reason. Links are sent at most 3 times per hour per account |
| The backend doesn't start | The last lines of `docker compose logs backend` say which variable is missing |
| The only admin lost their Google account | If they can still read that mailbox: make a new Google account with the same address and use **Connect your account**. If not, another Workspace Admin invites them under a new address. Without a second admin, someone has to change the address in the database: switching back to passwords doesn't help, because that needs the mailbox too |

## Replacing the secret

Google allows two secrets at once, so nobody notices: add a second secret on the client's page, put it in `.env`, run `docker compose up -d`, check that signing in works, then disable and delete the old one.

## Good to know

- **When someone leaves**, disable them in the app too (**Settings → Users**). Closing their Google account stops new sign-ins, but a browser that is already signed in here stays signed in for as long as it is used at least every 14 days.
- Accounts are tied to Google's own account number, not to the email address. Someone who later gets the same address doesn't get the old account.
- The app asks Google only for the account number, name and email address. It keeps none of Google's tokens and can't read mail, files or calendars. Nothing from Google is loaded on the app's pages.
- Connecting an AI assistant while your account isn't connected to Google yet? Connect your account first, then start again from the assistant.
- Two-step verification is Google's: turn it on for your organization there.
