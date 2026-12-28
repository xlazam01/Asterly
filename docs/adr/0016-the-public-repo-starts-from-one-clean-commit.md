# The public repo starts from one clean commit

Decided by the owner on 2026-12-28.

## Context

Downloads, the updater and the GPL's source link need a public repository. The repository used until now holds personal data in its history.
The current files were cleaned, but rewriting the history would not be
enough: GitHub keeps its own copy of every pull request.

## Decision

- The repository used until now is renamed and stays private, with its history, pull requests, issues and internal notes.
- A new `xlazam01/Asterly` starts from one commit with the cleaned files. It keeps the name, which the updater, the README and the User-Agent of
  the weather requests use. All work on the app goes on there.
- Internal notes stay private: the agent instructions, the planning handoff, the launch plan, UI reviews and four research notes. The ADRs
  and the other docs are public.
- Commits there use GitHub's private address.
- Open bugs and features are filed again there, ideas stay in the private tracker, and a security problem is filed only once it is fixed.
  GitHub cannot move an issue from a private to a public repository.
- Old issue numbers in code and docs stay as they are; `CONTRIBUTING.md` says where they point.
- CI runs on GitHub's own Windows runner, never on the owner's PC (ADR 0004).

## Consequences

- `git blame` in the public repo ends at the first commit; the reasons before it are in the ADRs.
- A clone of the private repo must point at its new name before the public one exists. Otherwise a push from it would publish the old history.
