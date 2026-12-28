# Credential store (ticket #234)

Decided 2026-11-14. The decision and its reasons are in `docs/adr/0009-secrets-live-in-the-system-store-of-each-machine.md`.

## What is kept, and where

- A secret is kept only in the system's own store on each machine. An entry holds the secret alone; the user name is in the
  configuration (the Site file for a device, `nina-instances.json` for a NINA instance).
- Keys follow one scheme, `Asterly <kind> <name>`:
  - `Asterly NINA <instance name>`: the password of a NINA instance with a Basic-auth user.
  - `Asterly device <site> <place>`: the password of a Site's device, place being `Power`, `Camera`, `AllSky` or `Light` (the MQTT broker's login for the pier light, #233).
  - `Asterly Polaris <name>` is reserved for the stations list (ticket #309).
  - `Asterly GitHub <account>`: the refresh token of the data sync sign-in (ticket #313, `docs/data-sync.md`). It is replaced at
    every refresh. It has no row on the Credentials tab (there is no password to type) and is not listed as not expected.
- A secret is at most 1280 characters on every system. Windows Credential Manager takes 2560 bytes and stores UTF-16, so this is its
  limit, kept everywhere so a secret that fits on one machine fits on all.
- Secrets are per machine: never exported, never synced, never in diagnostics.

## The store

`ICredentialStore` in `Planner.Core` (`Credentials.cs`), one file per system:

| System | Store | How | Verified |
| --- | --- | --- | --- |
| Windows | Credential Manager, generic credential, kept on this machine (does not roam) | `advapi32` calls | Contract tests run against the real store on the Windows station, 2026-11-14 |
| macOS | login Keychain, generic password, service `Asterly`, the key as account, not synchronizable (stays out of iCloud Keychain) | Security framework `SecItem` calls | **Not run yet.** Written on Windows; run `dotnet test tests/Planner.Core.Tests --filter "FullyQualifiedName~KeychainCredentialStoreTests"` on the MacBook |
| Linux | Secret Service (GNOME Keyring, KWallet), default collection, attributes `service Asterly` and `account <key>` | libsecret's `secret-tool`, the secret over standard input | **Not run yet.** The Windows station's WSL has no .NET SDK, `secret-tool` or keyring; run `tools/credentials-linux-test.sh` on a Linux with them |
| any, in tests | `MemoryCredentialStore` | a dictionary | Contract tests |
| none known | `UnavailableCredentialStore` | keeps nothing | Tests |

- `GetAsync` answers stored (with the secret), missing, or unavailable. Unavailable is the store failing (none on this system, locked,
  timed out); it is never shown as a missing or refused login.
- `SetAsync` replaces an entry of the same key in place, so a rotating token is never absent in between. It answers done, unavailable
  or too long. An empty secret or a key outside the scheme is a mistake in the code and throws.
- `RemoveAsync` is true when the entry is gone afterwards, also when there was none.
- `ListAsync` gives the keys that start with `Asterly `, never a secret.
- Serialising the refreshes of a rotating token is the caller's job (ticket #305).
- macOS: a call can wait on the system's own prompt, so it runs off the caller's thread. An unsigned development build is asked
  "allow access" again after a rebuild, because the Keychain ties an item to the program that wrote it; this ends once Asterly is signed.
- Linux: without `secret-tool` (package `libsecret-tools`), without a running Secret Service, or when a call takes longer than 10 s
  (a keyring waiting to be unlocked), the store is unavailable. Asterly installs nothing. `secret-tool search` prints each item's secret
  beside its attributes; the key list reads the attributes and drops the rest.
- The tests of a real store skip on the other systems, so a green run on Windows says nothing about macOS or Linux.

## Behaviour

- [CRED-001] Every store keeps the contract above. The same tests run against the store in memory and against the real store of the
  system the tests run on, under `Asterly test …` keys that are removed afterwards.
- [CRED-002] A system without a store keeps nothing and answers unavailable. Nothing is written in the clear instead.
- [CRED-003] A device's login is the user name from the Site file and the password from the store. A device with a user name whose
  password is missing, or whose store is unavailable, is not called (a wrong login counts toward a device's lockout); its card says
  "password missing" or "credential store unavailable". A device without a user name is called without a login.
- [CRED-004] In Settings, Sites, a stored password is never shown again. The field is empty and says "stored, type to replace". Saving
  with the field empty keeps the stored password, typing replaces it, and clearing the user name (or the device) removes it. A store
  that cannot keep the password is said in the save message; the Site file is still saved.
- [CRED-005] A NINA instance with a user whose password is missing, or whose store is unavailable, is not called; the status says
  why. An instance with a login is not added when the store cannot keep its password.

- [CRED-006] Settings has a Credentials tab. Its first row is the store of this machine with a mark: available or unavailable. Below
  it is every login the configuration expects (a NINA instance or a Site device that names a user): whose it is, the user, and a
  mark with a word, stored, missing or store unavailable. A row takes a new password (Store), runs the check its owner already has
  (Test: the NINA version routes, the Shelly state, the ONVIF connection, the all-sky picture; an RTSP camera is only played, so it
  has none) and can be removed. Entries under `Asterly ` that nothing expects are listed as "Not expected" with Remove. The list is
  built from the key list, so no secret is read to show it, and none is ever shown. It is read again when the tab is opened.
- [CRED-007] The CLI uses the same store: `asterly credential set <kind> <name>` (the secret from standard input or a masked prompt,
  never an argument), `asterly credential remove <kind> <name>` and `asterly credential list [--data <folder>]`, which prints keys with
  "stored", and with a data folder also the Site device logins that are "missing". No command prints a secret. Exit code 1 when the
  store is unavailable or refuses.
- [CRED-008] Diagnostics carry one line: the store's name, whether it answers, and how many logins are stored, missing and not
  expected. No key is given, since keys hold Site and instance names.

## Different from what was first agreed

- The password of a login can also be typed in its row on the Credentials tab, not only where the device or instance is edited. A
  NINA instance has no editor (it is added or removed), so without this a password missing on a second machine could only be given
  by removing the instance and adding it again.
- The Linux attributes are `service Asterly` and `account <key>`, not the single attribute `asterly <key>` of the earlier, never-run
  code: listing needs an attribute all entries share.
- The limit is counted in characters (1280), which is the 2560 bytes of Windows as it stores them.
- The CLI's reading order for a password it needs itself (environment variable, then the store, then a prompt) has no user on this
  branch: `asterly polaris-upload` is on another branch and gets it with the stations list (ticket #309).

## Changed on 2026-11-14

- Device logins were one entry holding user and password as JSON. They are now the user name in the Site file (`"user"`) and the
  password alone in the entry. Old entries are not migrated: the owner types the few device logins again, which overwrites them.
- NINA entries did not change.
- Sites and NINA instances cannot be renamed in the app, so no entry has to move. A Site renamed by hand in its file shows its
  passwords as missing and leaves orphan entries.
