# Source type pair and the Navy rail day look

Chosen by the owner on 2026-10-31 from five type systems and five day palettes shown side by side (a prototype page outside the repo).

## Type

- Source Sans 3 for all interface text, chart labels included, and Source Serif 4 for page headings (the `.serif` class). The two were drawn as a pair, so the serif headings sit with the text better than Newsreader did with DM Sans.
- One rule: a heading of a page or a section takes the serif; values (scores, Fit, Fill, times) stay in the sans, however large.
- Figures are tabular (`FontFeatures="+tnum"` on the window), so times and scores line up from row to row.
- Each weight is a fixed file of its own (Source Sans 3 Regular, Medium, Semibold, Bold; Source Serif 4 Regular, Semibold) from Adobe's release branches. Avalonia uses only the default instance of a variable font, so the first build drew Medium and SemiBold as a smeared fake bold of Regular. `InterfaceFontAppTests` checks that every weight loads as a real face.
- Body text is Regular by day, as in the chosen design (DM Sans needed Medium; Source Sans does not), and stays SemiBold at night (#128).
- Source Sans figures are tabular by default and so wider than DM Sans's. On the Best for tonight cards a window with two stretches no longer fit beside the hours, so the window now has a line of its own on every card and the cards stay one height.
- Text drawn in code takes the font the control inherits (`ThemeBrush.Face`), not `FontFamily.Default`. Before this, chart labels were in Segoe UI, a third face on screen.
- Night mode keeps the same faces; its weights and brightness steps do not change.

## Day look (Navy rail)

- The light look has a dark navy sidebar beside a white work area, so choosing (left) and reading (right) are two places.
- The sidebar is a `ThemeVariantScope` in the `Rail` variant (`RailPalette`), which inherits the dark theme and sets the navy fills. Dark mode and night mode leave the sidebar in the window's own theme.
- The work area uses navy-tinted text and greys and a blue accent (`#2563A8`) for lines. The accent stays off the green, yellow and red axis, so it is never read as a signal (docs/adr/0005). The signal colours did not change.
- No grey fills. Buttons are white with a thin rule; list panels, tab strips and open sections take a faint navy tint (`#F6F8FB`) or white. On the rail, buttons are a step lighter than the navy and the stage list sits straight on it. On the week strip only the planned night carries the accent; the other nights have a thin rule (`AsterlyWeekEdgeBrush`, which keeps the line colour in dark and night mode).
- Read-only fields take a faint navy tint, neutral gauges (Moon lit, dark left, the Moon above the horizon) a muted navy (`AsterlyGaugeBrush`), and the keogram's terrain a navy-grey. The keogram's hours outside the go windows are washed toward white by day (`AsterlyShadeBrush`) instead of darkened. Dark and night mode keep their values.
- Grey stays only where it means something: a signal with no score (docs/adr/0005) and a disabled control.
- The headless test `Screenshots_of_the_light_look_are_rendered_headless_and_saved` keeps pictures of every stage, the Pick tabs and every Settings tab in this look, to compare against the design.
- The Fluent accent of check boxes and similar controls still follows Windows; it is not part of this palette.

## Dark look (Navy rail, dark)

Added on 2026-10-31 at the owner's request, so the dark look is not left grey and black beside the new light one.

- The sidebar takes the same navy rail (`RailPalette`) in the dark look; only night mode keeps its own theme.
- The work area is a deep navy (`AsterlyWindowBrush` #0D1524, set on the window: overriding Fluent's window brush breaks its control styles), with navy-tinted text (#E3E9F3), dim text, rules, tracks and the keogram's grid and terrain.
- Cards, buttons, list panels, tab strips, open sections and read-only fields are navy steps with thin rules, not Fluent's translucent grey. Selection is a navy step, not the accent.
- The accent for lines is a lighter step of the light look's blue (#7FA9E3), still off the green, yellow and red axis. The signal colours do not change.
- Night mode overrides every one of these keys with its red steps, and `NightModeTests` still checks that night screens are only red and black.
- The look is chosen in the top bar beside Night mode (Dark or Light, Dark the default) as well as in Settings; it applies at once and is remembered. Night mode replaces it while on, so the choice is disabled then.

## Not chosen

Inter as one family, IBM Plex with Plex Mono, Atkinson Hyperlegible; the current grey palette, a monochrome palette, Dusk indigo, and a colour-blind-safe palette with Okabe-Ito signals. Atkinson Hyperlegible and the Okabe-Ito signals stay worth another look if night readability or colour blindness becomes a problem.
