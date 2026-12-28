# Profile editors edit the owner's files in place, one Settings tab each

The profile editor (#53) is split into Sites with dated horizons (#145), Rigs (#146) and general settings (#147), built one after the other. They share one shape so that each new part slots in the same way. Decided with #145 on 2026-10-30, following the owner's decisions of 2026-10-22 (the editor edits the owner's files directly) and #129 (one Save bar for the whole Settings page).

## The shape

- **One tab per profile kind** on the Settings page: Rigs, Sites, and what #147 adds. A tab holds a chooser of the files of its kind, a New button, and the form of the chosen file.
- **One interface**, `IProfileEditor` (`src/Planner.App/ViewModels/ProfileEditor.cs`): `Tab`, `IsDirty`, `Message`, `SaveNow()`, `Revert()`. `SettingsViewModel` keeps a list of editors and knows nothing else about them: the Save bar lists the tab of every dirty editor, Save saves each dirty one, Revert reverts each. A new editor is one more entry in that list plus its tab's XAML.
- **The form holds text, the file holds values.** Fields are strings as typed, so a half-typed number is not lost; the editor checks them on Save ("Latitude must be a number.", "Horizon from 2026-10-21, point 2: altitude must be from 0 to 90.") and collects every problem in one message. Nothing is written while one is wrong.
- **The loader is the final check.** Each kind has a `Write` in `Planner.Data` (`RigFile.Write`, `SiteFile.Write`, `HorizonFile.Write`) that edits the JSON in place, then reads the result back with the same `Parse` the app loads with. A value the loader would refuse is refused with the loader's own message and the file stays as it was. The file is replaced in one step (`FileText.Replace`: a temporary file, then a move).
- **The owner's file stays the owner's.** Fields Asterly does not know are kept, on the file and on list items that keep their key (a filter by name, a horizon by date). A default is not added to a file that did not have it. A damaged file or one with a newer schema is never overwritten. A new file may not take an existing name; the name is the file name (letters, digits, `-`, `_`). Nothing is renamed or deleted in the app.
- **After a save** the editor calls back with the name; the app refreshes its choices (sidebar dropdowns, Settings defaults) without a restart and plans again when the saved file is the one in use.

## Sources

Every value keeps its source. In an editor:

- An optional value with a built-in default (a Site's minimum altitude, its pier) shows "default" or "manual" and has a Reset that puts the default back, as the Basic and Expert lines do.
- A value the file records with a source (a Site's sky darkness, a horizon's source) shows that source. It stays as filed while the owner edits other fields, and becomes "manual" once the owner changes the value itself; an imported horizon keeps its file name as source until one of its points is edited.
- The manual sky darkness set "by hand" over the Site in use (#107, DATA-003) stays a separate value kept beside the file, never written into it, with its own Reset. The editor changes what is filed; the override changes what is used.

## Why

One shape keeps the three parts consistent for the owner (one Save bar, one way to fail, the same words) and lets #146 and #147 add a tab without touching the Save logic. Using the loader as the validator means the editor can never write something the app would refuse at the next start, and the messages are the same ones the owner sees when a hand-edited file is wrong.
