# Asterly is free software under GPL-3.0-or-later

Decided by the owner on 2026-12-17, before the repository goes public.

## Context

The repository had no licence, so it was "all rights reserved" by default, while the launch and the brand say "free and open
source" (docs/adr/0012). The owner's other projects (OpenWheel, OpenRoto, AstroUniBoard) are GPL-3.0-or-later for their software.
The options weighed were GPL-3.0, MIT and MPL-2.0 (NINA's licence).

## Decision

- Asterly's source is licensed under the **GNU General Public License, version 3 or (at your option) any later version**
  (`GPL-3.0-or-later`). `LICENSE` in the repository root is the unmodified text from gnu.org.
- The published zip carries it as `LICENSE.txt`, and its `README.txt` names the licence and the source address (`tools/publish.ps1`).
- The parts catalogue (`catalogue/parts/`), "published under the app's licence" (docs/parts-catalogue.md), is under the same licence.
- Third-party code and data keep their own licences (`docs/third-party.md`): the MIT libraries, libgit2 (GPL-2.0 with the linking
  exception), LibVLC (LGPL-2.1, dynamically linked), the fonts (OFL 1.1), OpenNGC (CC BY-SA 4.0, shipped beside the app). All of
  them can be combined with a GPL-3.0 program.

## Why

- Anyone can use, change and share Asterly, and a fork that is distributed must stay open under the same terms, so nobody can turn
  it into a closed paid app. That fits the donations-only funding (docs/adr/0012): the app stays whole for everyone.
- The same licence as the owner's hardware projects, so the brand line "free and open source" means one thing.
- "Or later", as in those projects.

## Consequences

- Outside contributions come in under the same licence (inbound = outbound); no contributor agreement for now. A later change of
  licence would need every contributor's consent, so decide before accepting outside code if that might ever be wanted.
- A NINA plugin sharing the engine (#8) would be GPL-3.0 too. NINA is MPL-2.0, which allows that combination; check NINA's plugin
  rules before building one.
- The source files carry no per-file licence headers; the root `LICENSE` covers the repository.
