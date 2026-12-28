# Contributing

Bug reports help most: use the [bug form](https://github.com/xlazam01/Asterly/issues/new/choose). For a security problem see
[SECURITY.md](SECURITY.md).

## Code

Open an issue before you write anything larger than a small fix, so the work isn't wasted. Contributions come in under the project's licence,
GPL-3.0-or-later.

You need Windows and the .NET 8 SDK. Run this before you open a pull request; it builds, runs every test and checks the requirement list:

```powershell
powershell -File tools/ci.ps1
```

- The words used in the app and the code are in [GLOSSARY.md](GLOSSARY.md), the decisions behind them in [docs/adr](docs/adr).
- Expected values for the sky (altitudes, the Moon, twilight) come from Astropy (`tools/golden`). They are never adjusted to make a test pass.
- No real coordinates, addresses, passwords or FITS files in the repository. Tests use the Prague example Site and `192.0.2.x`.

## Old issue numbers

Asterly was developed in a private repository before this one. A bare number such as `#438` in the code and docs points to that private
tracker, not to an issue here, unless an issue here says otherwise. Write new references as full links.
