# Two-factor authentication

After your password, TimeOps asks for a 6-digit code from an app on your phone. Someone who finds out your password still
cannot sign in. Everyone turns it on for their own account; a system admin can [require it](#require-it).

Any authenticator app works (Google Authenticator, Microsoft Authenticator, 1Password, Bitwarden, the Passwords app of an
iPhone, ...). The app needs no Internet and no account with TimeOps.

## Turn it on

1. Open the account menu at the top right → **Two-factor authentication** → **Set up**.
2. Type your password and press **Continue**.
3. In your app, add an account and scan the QR code. If you cannot scan it, type the key under it.
4. Type the 6 digits the app shows and press **Turn on**. You have 10 minutes for this; afterwards start again.
5. **Save the 10 recovery codes**, for example in your password manager or on paper. They are shown only now.

Your other browsers and devices are signed out within 5 minutes, and all your open terminals close. Your
[access tokens](access-tokens.md) keep working and need no code.

To use two devices, scan the same QR code with both before you press **Turn on**.

## Sign in

Type your email and password as before, then the code from the app. Each code works once: if you just used it, wait for the
next one (at most 30 seconds).

Without your phone, press **Use a recovery code**. Each recovery code works once.

After 5 wrong passwords or codes, your account is locked for 5 minutes.

## New phone, lost phone

| Situation | What to do |
|---|---|
| New phone, the old one still works | **Two-factor authentication → Set up again**, confirm with a code of the old phone, scan with the new one |
| Phone lost | Sign in with a recovery code, then **Set up again** and confirm with another recovery code |
| Phone and recovery codes lost | Ask a system admin to [reset it](users.md#reset-two-factor-authentication). You then sign in with your password alone: set it up again |
| The same, and you are the only system admin | [Reset the password](reset-password.md) on the machine that runs TimeOps: it also turns two-factor off |
| Few recovery codes left | **New codes**: the new ones replace all the old ones |

**Turn off** asks for your password and a code, and deletes the recovery codes. It is not there while two-factor is required
for you.

## Require it

For system admins: **Settings → Security → Require two-factor authentication**.

| Choice | Who must use it |
|---|---|
| Nobody | Everyone decides for themselves (default) |
| System admins | System admins |
| Everyone | Every user |

Turn it on for your own account first. The choice counts at once: whoever has not set it up yet sees only the setup page
until it is done, also where they are already signed in, and their open terminals close. Tell them before, so that they have
an app ready.

[Access tokens](access-tokens.md) keep working without a code.

## A code is refused

- The time on the phone or on the server is wrong. Switch on automatic time on the phone; on the server, check `timedatectl`.
- The code was already used, or belongs to another account in the app.
- You set up two-factor again: the old entry in the app no longer works. Delete it.

Nobody from TimeOps ever asks for your code. Type it only on your own TimeOps address.
