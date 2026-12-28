# Secrets live in the system store of each machine

Decided with the owner on 2026-11-14 (ticket #234). Details and what was verified: `docs/credentials.md`.

## Decision

- A secret (a password, later a token) is kept only in the credential store of the system Asterly runs on: Windows Credential Manager, the
  login Keychain on macOS, the Secret Service on Linux. A phone or tablet head brings its own store behind the same interface.
- No configuration file holds a secret. The data folder, the data repo, `nina-instances.json` and diagnostics carry none.
- An entry holds the secret only. The user name is configuration and lives in the file that names the device or instance.
- The key is derived from what the secret belongs to, `Asterly <kind> <name>`. Configuration does not name an entry.
- Secrets are per machine. They are never exported or synced. A second machine shows the login as missing and asks.
- A system without a store keeps nothing and says so. There is no file fallback, encrypted or plain.

## Why

- The configuration is meant to be storable in git, and the data repo is shared between machines. A secret in either leaks with it.
- The system store is already protected by the user's login, and the user can inspect and remove entries with the system's own tools.
- A file fallback needs a key, and the key has nowhere safe to live. Typing a password again is the smaller harm.
- Derived keys cannot dangle and need no extra field. The cost is accepted: one login used by two devices is typed twice, and a
  Site or instance renamed by hand in its file leaves an orphan entry, which Settings lists and removes.
- Per machine, because a synced secret would have to leave the store.

## Considered and not chosen

- Named credential entries that configuration references (ticket #234 as first written): more to manage, and references can dangle.
- User name and password together in one entry (how device logins were kept until now): the row could not show the user without
  reading the secret, and each kind of login had its own shape.
- An encrypted file beside the settings for systems without a store: see above.
