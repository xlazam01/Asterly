# The NINA export clones the user's template; rotation is solved in the sequence

The export takes the owner's own NINA Advanced Sequencer template, fills in the target, sky position angle, filter segments, flats block and backup target, and refuses to run when no template has been provided. Asterly does not build sequences from scratch, and generating or modifying the template itself is a later nice-to-have. Rotator calibration is left to plate solving inside the NINA sequence, so Asterly exports only the sky position angle and keeps no rotator offset.

Changed 2026-12-28 (owner): Asterly ships one simple template of its own, `nina/simple.template.json`, so that anyone can export without preparing one first. It is used only when the owner has none; the export still clones a template and adds no step that is not in it. Its limits are in `docs/nina-template.md`.

Building sequences from scratch would tie Asterly to NINA's internal sequence format and discard the equipment-specific setup the owner already trusts. Calibrating the rotator in Asterly would need plate-solved FITS headers that do not exist yet.
