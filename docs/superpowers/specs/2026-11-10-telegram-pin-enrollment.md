# Telegram PIN enrollment

## Goal

Replace the manually maintained Telegram user ID allow-list with a shared PIN enrollment
flow. An unregistered user can become authorized by entering the configured PIN, and their
Telegram user ID remains registered across application restarts.

## Proposed behavior

- Configure the shared PIN as `Telegram:EnrollmentPin` (environment variable
  `Telegram__EnrollmentPin`). Do not commit the real PIN or log it.
- Only private chats can enroll. When an unregistered user sends `/start`, ask them for the
  PIN; while enrollment is pending, accept the next text only as a PIN and do not route it
  to bot commands or the grocery-list conversation.
- On a correct PIN, persist the Telegram user ID and authorize it immediately. Future
  messages and callbacks from that user follow the normal bot flow.
- Persist failed-attempt counts and lockout state by Telegram user ID, so restarting the
  process does not reset them. After three incorrect PINs, reject further enrollment for
  that user.
- Keep registered users and lockout records in SQLite. Avoid storing the PIN in SQLite;
  compare against configuration without logging or echoing attempted PINs.
- Do not configure or use a Telegram ID allow-list. Do not expose grocery commands or
  conversation handling to unregistered or locked-out users.

## Security notes

- Share the PIN out-of-band only with intended users. Anyone who learns the shared PIN can
  enroll their own Telegram account.
- Apply enrollment only in private chats, not groups, to avoid exposing the PIN to other
  group members.
- A lockout is associated with a Telegram user ID. It does not prevent someone from trying
  with a different Telegram account.

## Selected defaults

1. Three failed attempts cause a permanent lockout until an operator manually clears the
   user's lockout record in SQLite.
2. `/start` in a private chat begins enrollment; the next non-command text is interpreted
   as the PIN.
3. Use PIN enrollment as the only authorization mechanism; do not retain the old
   `Telegram:AllowedUserIds` setting.
