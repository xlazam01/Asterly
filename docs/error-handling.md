# Unexpected errors and the log file (issues #482, #483, #484)

Decided 2026-12-28, after the pre-release review found that any error nobody foresaw closed Asterly with no message and no trace.

## What happens to an error

Errors that code expects (a file that cannot be read, a service that is off) are handled where they occur, as before. For everything else
(`src/Planner.App/UnexpectedErrors.cs`):

| Where | What the user sees | Then |
|---|---|---|
| A command, the minute tick, a click, anything on the window's thread | The error line: "Something unexpected went wrong. Asterly keeps running. Details: <log file>" | Asterly keeps running |
| While a plan is made | "The plan could not be made because of an unexpected error" with the log file | The next refresh tries again |
| The startup checks | The line "Startup failed", with Check again, Open Settings and Quit | The screen stays |
| A task nobody waits for, and the plain (not async) tick of a timer, which Avalonia runs as one | Nothing | Log only, written when .NET cleans the task up |
| Another thread, or before any window is open | A message box with the log file | Asterly closes; .NET ends the process here whatever the app does |
| More than 10 window errors in 10 seconds | The same message box | Asterly closes, since a control that fails each time it is drawn would never recover |

Two parts of the app contain their own failures:

- **Forecast sources** (`PlanService`): whatever goes wrong in MET Norway, 7Timer or Open-Meteo makes that source "not available". The
  last good forecast of the session stays in use, as for a failed refresh, and the Night is planned either way.
- **Data sync** (`SyncViewModel`, `GitHubSignIn`): a timeout, or an answer that is not GitHub's (a Wi-Fi sign-in page), counts as "GitHub
  could not be reached": the mark says Offline, the login is kept and the next tick tries again. A file that cannot be written and any
  other failure show as "Needs attention". A Save that could not be committed is kept for the next try.

## The log file

`%LOCALAPPDATA%\Asterly\logs\asterly.log` (`src/Planner.Core/AppLog.cs`). At 1 MB it becomes `asterly.1.log`; three files are kept. It
holds one line per start (Asterly, .NET and Windows versions) and each unexpected error with its stack; the same error again in a row
takes one line. Asterly never sends it anywhere. Settings, Diagnostics names the file and does not copy it in.

Before a line is written, `LogText.Clean` takes out:

- passwords, tokens and authorization headers
- numbers with two or more decimals, since they may be coordinates (the forecast cache files are named by them)
- the path and query of every web address, and the whole address of a device or station
- IP addresses and e-mail addresses
- the Windows user folder, written as `~`

Names the user chose, such as a Site's file name, and a device's host name can still appear in an error's text.

The command line writes no log.
