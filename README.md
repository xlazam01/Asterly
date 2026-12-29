# Asterly

<p align="center"><a href="https://ko-fi.com/curlycz"><img src="https://ko-fi.com/img/githubbutton_sm.svg" alt="Support me on Ko-fi"></a></p>

Asterly is an astrophotography planner for Windows. It answers four questions for tonight: is the sky good enough, what to image, how it
is framed, and whether the rig is ready.

![The Today page: a Go verdict with the usable hours, the best targets for the night and the week ahead](docs/images/today.png)

*Forecast data: MET Norway (CC BY 4.0, NLOD) and 7Timer!*

**This is a test version.** It has been used on one rig, the author's. Yours will find things, and
[bug reports](https://github.com/xlazam01/Asterly/issues/new/choose) are what this version is for.

## What it does

- **Today:** a Go, Marginal or No-go verdict with the usable hours, from the forecast, the seeing, the Moon and the target's altitude.
- **Weather:** the MET Norway forecast beside other weather models, and a satellite loop that is compared with the forecast.
- **Targets:** the night's targets in order, each with a score and the reasons behind it.
- **Projects:** hour goals per filter, followed across nights.
- **Framing:** the field of view of your rig on a sky picture, with mosaics.
- **Preflight:** checks before the night, and a flats plan.
- **Export:** the night as a NINA Advanced Sequencer sequence, or to a Polaris station.
- **Site:** an all-sky camera, a site camera and the pier power, if you have them.
- **Night mode:** the whole window in dark red.

Every value says where it comes from, and a value you type in is kept until you reset it.

## Try it

You need Windows 10 or 11, 64-bit. Nothing is installed: the zip holds everything.

1. Download `Asterly-<version>-win-x64.zip` from [Releases](https://github.com/xlazam01/Asterly/releases).
2. Unpack it. It makes one folder, `Asterly`; keep your own files out of it, because an update replaces it as a whole. Do not start it from
   inside the zip, and do not unpack a newer version over an older one.
3. Start `Asterly.exe`. Windows warns about an unknown publisher, because the app is not signed: choose **More info**, then **Run anyway**.
4. Follow the first start wizard. It asks for your Site (coordinates and elevation) and your Rig (telescope, camera, filters), and which
   online sources you want.

To check the download first, compare the result of this with the `.sha256` file beside the zip:

```powershell
Get-FileHash Asterly-<version>-win-x64.zip
```

## What to look at

[Trying Asterly](docs/try-v1.md) goes through the app page by page. In short:

- Is the order of targets what you would pick yourself? If not, which one is wrong, and why?
- Are the numbers right for your rig: field of view, usable hours, the Moon?
- Does the verdict match the sky you got?
- Does the exported sequence load in your NINA with every step, and are the filter names right?
- Is any wording unclear, or anything missing from a page?

## Known limits

- **The NINA export is new.** It fills a simple built-in template, which loads in NINA 3.2, but no exported sequence, for NINA or Polaris,
  has run through a whole night yet. Read it through and try it with NINA's simulators before you use it on your equipment.
- Filter names in your Rig must be the same as in your NINA profile. NINA does not report a name it does not know: it images with the
  filter that is in place.
- Do not run the sample template in `data-samples/nina`: it holds the steps of another rig. What the built-in one does, and how to use your
  own, is in [docs/nina-template.md](docs/nina-template.md).
- Smart telescopes (Seestar, Dwarf and others) can plan and frame, but not export.
- The satellite loop covers Europe, Africa and the Atlantic. Elsewhere you get the forecast without it.
- No planets as targets, and no re-planning during the night.
- On Windows a site camera has to offer RTSP over TCP.
- English only, Windows only.

## Report a problem

Open a [bug report](https://github.com/xlazam01/Asterly/issues/new/choose). The form asks for what happened, what you expected and the text from
**Settings > Basic > Diagnostics**. Equipment missing from the parts catalogue has its own form there.

Issues are public, so leave out coordinates, addresses and passwords, also in screenshots. Report a security problem privately instead:
[SECURITY.md](SECURITY.md).

## What goes over the network

There is no account, no Asterly server and no telemetry. These services are asked directly from your PC:

| Service | When | What it gets |
|---|---|---|
| MET Norway, 7Timer!, Open-Meteo | each one you switch on | your Site's coordinates |
| EUMETSAT (satellite) | while the MET Norway forecast is on | the area around your Site |
| CDS (sky pictures) | when sky pictures are Online | the target's position |
| OpenStreetMap (map) | while the Site page shows its map | the map squares around your Site |
| GitHub (updates) | at start, unless switched off in Settings > Basic > Updates | the Asterly version |
| Your own GitHub repository (sync) | only after you set it up | your data folder |

## Your files

- Sites, Rigs and Projects are plain JSON files in your data folder, by default `Documents\Asterly`.
- Settings are in the same folder. Saved pictures, stations and the log are in `%LOCALAPPDATA%\Asterly`.
- Passwords are in the Windows Credential Manager.

To remove Asterly, delete the folder you unpacked. Delete the two folders above as well if you do not want to keep your data.

## Build it yourself

You need Windows and the .NET 8 SDK. This starts the app with a copy of the sample data:

```powershell
powershell -File tools/run-app.ps1
```

## Support

Asterly is free. A coffee keeps the skies clear. Every feature is included and there is no paid tier. If it is useful to you, tips
go to [ko-fi.com/curlycz](https://ko-fi.com/curlycz).

## Licence

Asterly is free software: GPL-3.0-or-later, see [LICENSE](LICENSE). Third-party code and data keep their own licences,
listed in [docs/third-party.md](docs/third-party.md).
