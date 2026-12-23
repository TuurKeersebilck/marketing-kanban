# Sign in with Google

People sign in with an email address and a password. You can add Google next to it: a **Continue with Google** button on the sign-in page and on the invitation. Everyone then uses what suits them, so someone without a Google account still gets in.

| | Password | Google |
|---|---|---|
| Available | always | when `GOOGLE_CLIENT_ID` and `GOOGLE_CLIENT_SECRET` are set in `.env` |
| Accepting an invitation | choose a name and a password | **Continue with Google**, with the account of the invited address |
| Signing in | email and password | **Continue with Google** |
| Can't get in | **Forgot password?** sends a link | **Connect Google** sends a link |
| Who can use it | anyone with an email address | depends on the [audience](#1-create-the-client-at-google) you choose at Google |

An account has **one way in at a time**. Connecting Google removes the password, and choosing a new password disconnects Google. People change it themselves, in **Settings → Profile** or on the sign-in page, always through a link sent to their own email address.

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
   - **Internal** if you use Google Workspace and Google is for your own colleagues. People from outside sign in with a password: Google refuses them, also when you invited them.
   - **External** if people from outside should be able to use Google too, or if you don't use Google Workspace. An invitation is still needed to get in.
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

1. Open the app in a private window. The sign-in page shows **Continue with Google** above the email and password.
2. Choose **Continue with Google** with an account that has no invitation. You should see "This Google account doesn't have access". This proves that Google and the app understand each other, and that strangers stay out.
3. Now get in yourself:
   - **New installation:** see [the first admin](#the-first-admin).
   - **Existing installation:** sign in as you always did. See [accounts that already have a password](#accounts-that-already-have-a-password).

## The first admin

With no users in the database, the backend creates a Workspace Admin at startup:

- **With `ADMIN_EMAIL` and `ADMIN_PASSWORD`:** sign in with those. You can connect Google afterwards.
- **With only `ADMIN_EMAIL`, and Google set up:** that address, which must be the address of a Google account, gets an email with a link to connect it. The link works for 7 days; **Connect Google** on the sign-in page sends a new one.

A typo in `ADMIN_EMAIL`, or the email never arrives? In the second case, as long as that admin hasn't connected and there are no other accounts, correct the address, or set `ADMIN_PASSWORD` after all, and restart. With a password you sign in right away, and the link in the email stops working.

Invite a second Workspace Admin soon. If the only one loses their mailbox, nobody else can let them back in.

## Accounts that already have a password

Nothing changes for them until they want it to. Someone who prefers Google opens **Settings → Profile**, chooses **Connect Google**, and follows the link in the email. The Google account must have the same address as the account in the app; an address can't be changed there.

Connecting removes the password, signs the person out on their other devices, and disconnects their AI assistants.

## Taking Google away again

Remove both `GOOGLE_` variables and restart. People who signed in with Google have no password: they choose one through **Forgot password?**. Everyone else notices nothing.

## When something goes wrong

| What you see | What to do |
|---|---|
| Google says `redirect_uri_mismatch` | The address under **Authorized redirect URIs** isn't exactly `APP_URL` + `/api/auth/google/callback`. After a change, Google can take from 5 minutes to a few hours to use it |
| Google says `org_internal`, or that the app is only for one organization | The audience is **Internal** and this person is outside your organization. They can use a password instead: open the invitation again and choose one, or use **Forgot password?**. Or change the audience to External |
| Google says `invalid_client` before you can choose an account | `GOOGLE_CLIENT_ID` is wrong, or the client was deleted |
| "Signing in with Google didn't work" for everyone, after choosing an account | Look in `docker compose logs backend` for `Google sign-in failed`. `invalid_client` there means a wrong or deleted secret. Also check that the server can reach `accounts.google.com`, `oauth2.googleapis.com` and `www.googleapis.com`, and that its clock is right |
| The same, for one person | They waited more than 15 minutes at Google, or their browser blocks cookies. Try again |
| "This link is for another address" | They chose another Google account than the one invited. Choose the right one, choose a password instead, or invite the address they do use |
| "You have an account here, but it isn't connected" | Sign in with the password, or use **Connect Google** once |
| "Email or password is incorrect" for someone who uses Google | They have no password. **Continue with Google**, or **Forgot password?** to choose one instead |
| A `502` from your own reverse proxy when coming back from Google | Its header buffer is too small. For nginx: `proxy_buffer_size 16k; proxy_buffers 8 16k;` |
| No email arrives | Check `SMTP_*`, and the log for the reason. Links are sent at most 3 times per hour per account |
| The backend doesn't start | The last lines of `docker compose logs backend` say which variable is missing |
| The only admin lost their Google account | If they can still read that mailbox: **Forgot password?** gives them a password instead. If not, another Workspace Admin invites them under a new address. Without a second admin, someone has to change the address in the database |

## Replacing the secret

Google allows two secrets at once, so nobody notices: add a second secret on the client's page, put it in `.env`, run `docker compose up -d`, check that signing in works, then disable and delete the old one.

## Good to know

- **When someone leaves**, disable them in the app too (**Settings → Users**). Closing their Google account stops new sign-ins, but a browser that is already signed in here stays signed in for as long as it is used at least every 14 days.
- Accounts are tied to Google's own account number, not to the email address. Someone who later gets the same address doesn't get the old account.
- The app asks Google only for the account number, name and email address. It keeps none of Google's tokens and can't read mail, files or calendars. Nothing from Google is loaded on the app's pages.
- The app has no two-step verification of its own. People who use Google get Google's: turn it on for your organization there.
- You can't require Google: whoever has an invitation can choose a password. With an invitation in the wrong hands, a password lets that person in and Google doesn't, so send invitations to the right address.
