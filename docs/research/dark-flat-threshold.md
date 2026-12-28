# Dark flats: is a ~3 s threshold sound?

Researched 2026-10-20. Primary sources only; unverifiable items are marked **unverified**.
Rig: Player One Poseidon-C (Sony IMX571, cooled), EL panel, NINA. Jasno camera setting "darks" defaults to `none`.

## Short answer

- A ~3 s cutoff is a reasonable engineering heuristic but **no primary source states 3 s**.
- The closest primary statement is Siril's: flats are "generally less than 5s", and dark flats are worth it for long ones (>10 s, narrowband) [S2].
- For a cooled IMX571 at -20 C, thermal signal in a few-second flat is negligible (dark current figure unverified, see 1).
- Better rule: calibrate flats with a **bias/offset level** by default; take **matching-exposure dark flats** only when flats are long.

## 1. Are dark flats needed for modern CMOS like the IMX571?

- Flats are shot in bright light, so thermal signal in them is small. Siril's author argues dark flats are "most of the time" useless and a master bias suffices [S2].
- What a flat does need is its **offset (bias level) removed**. Siril docs: the offset is subtracted "whether it is a masterbias or simply a level" [S1].
- Dark flats matter when flat exposure is long. Siril: justified for long flats, e.g. narrowband above ~10 s [S2]. Siril's calibration page says if offset removal is not enough "you need to shoot dark flats, or at least to assess their level" [S1].
- Amp glow is the other exception: Siril says a camera with strong amp glow may need dark flats, since nothing else corrects it [S2]. ZWO describes the IMX571-based ASI2600MC Pro as zero-amp-glow [S6]; **unverified** (search-tool summary only, manual not read).
- Player One lists dark current for the Poseidon at 0.000105 e/s/px at -20 C and 0.001178 e/s/px at 0 C [S5]. **Unverified**: obtained via a search-tool summary; the PDF could not be parsed. If correct, a 3 s flat at -20 C accumulates about 0.0003 e- per pixel (my arithmetic), far below read noise; even 30 s is about 0.003 e-.
- Conclusion: for a cooled IMX571 with an EL panel (flats typically sub-second to a few seconds), thermal signal in flats is not a practical concern. Dark flats mostly act as an expensive bias substitute.

## 2. Is there a basis for ~3 s, or another number?

- No primary source gives 3 s. Findings:
  - Siril blog: flats "generally less than 5s"; long = more than 10 s in some narrowband cases [S2].
  - NINA Flat Wizard docs give no threshold; exposure limits are user-set min/max, and darks are taken "for each exposure time" [S3].
  - PixInsight tutorial: skip dark flats entirely, rely on bias plus a scaled master dark [S4].
  - DeepSkyStacker docs: dark flats are optional, no threshold [S7].
  - ZWO / Player One / Sony: no flat-specific threshold found.
- So 3 s is **not supported as a specific number**. It sits below Siril's 5 s and 10 s figures, so it is conservative, not wrong.
- If a number is wanted, 10 s (where Siril says dark flats start to be justified) is the best-sourced anchor; both are heuristics from a software author, not measurements.
- The physically right criterion is thermal signal vs read noise, which depends on sensor temperature, not exposure alone. A fixed seconds cutoff only holds for a cooled sensor; a warm sensor shifts it (0 C is about 11x the -20 C dark current per [S5], unverified).

## 3. Alternative: bias/offset vs matching-exposure dark flats

- **Dark flat** = dark matching the flat's exposure, gain, offset (and temperature). NINA's "Trained Dark Exposure" instruction takes darks at the trained flat settings (filter, exposure, gain, offset) [S3b]. A PixInsight admin says a flat dark is just a matched dark [S4b, forum, anecdotal, unverified].
- **Bias/offset**: Siril recommends a synthetic constant level instead of a master bias, e.g. an expression like `=64*$OFFSET` in ADU, which adds no noise [S1][S2]. It needs a fairly flat bias: true of modern sensors, not some old CCDs [S2].
- PixInsight tutorial: flat calibration requires bias and dark subtraction; skip dark flats since the master dark is rescaled (Optimize); keep a bias library [S4].
- DeepSkyStacker: bias is shot at the shortest possible exposure, temperature unimportant; flats are matched on ISO only [S7].

### Interaction with a "darks: none" setting

- "Darks: none" for lights does not mean nothing for flats: flats still need the **offset removed** or the flat ratio is wrong. Siril says to correct with offset "if you have not shot darks" [S1].
- So Jasno should treat flat-offset handling separately from light darks. With darks none, the flat plan is bias frames or a synthetic offset, not dark flats.
- The NINA Flat Wizard cannot take darks in Sky Flats mode, since exposure varies per frame [S3]. Dark flats do not fit sky-flat workflows; bias does.

### IMX571 pitfalls

- **Zero-clipping**: Siril warns never to use offset 0 when measuring bias, since statistics get distorted by clipping [S8] (via search summary).
- **Offset must be fixed and known**, shared by flats and lights. Siril's `$OFFSET` multiplier is camera-specific (its 294MC example 64, 2600MC example 10) [S8]. The Poseidon multiplier is **unverified**; it must be measured.
- Player One's manual tests offset with 10 s darks and notes a good-looking histogram does not guarantee a sensible black level [S5]. **Unverified** (search summary).
- Player One's sample dark uses gain 0, offset 10 at -20 C, 300 s, while another table lists zero-gain offset 20 [S5]. Sources disagree; do not hard-code an offset. **Unverified.**
- **Minimum exposure**: whether the Poseidon driver honours ultra-short bias exposures, and whether IMX571 bias is stable there, could not be verified from Player One, ZWO or Sony documents. **Unverified.** Prefer the synthetic level, or a short but not minimum exposure.
- Bias level and read noise change with gain, so offset/bias must match the flat's gain (inference; DSS matches ISO for DSLRs [S7]).

## 4. Recommendation

- **Setting name**: `flatDarkMinExposureSec` ("Take dark flats when flat exposure is at least...").
- **Default**: `10` s for cooled cameras, backed by Siril's ">10 s" point [S2]. Below it, use bias/offset for flats. 3 s has no source; below 5-10 s dark flats add time and noise without evident benefit. If Martin prefers 3 s, accept it as a user preference, not a sourced figure.
- **On/off**: the threshold applies only when the camera `darks` setting is not `none`. When `none`, expose a separate `flatOffsetCorrection` choice: `synthetic offset` (default), `bias frames`, `none` (discouraged), because flats still need offset removal [S1].
- Always warn: Sky Flats mode (no dark flats possible) [S3]; amp-glow cameras (dark flats may be needed) [S2]; uncooled sensors (threshold should drop; no number sourced).
- Store the measured offset multiplier per camera profile; do not default it.

## Sources (accessed 2026-10-20)

- [S1] Siril Calibration docs: https://siril.readthedocs.io/en/stable/preprocessing/calibration.html
- [S2] Siril, "Enough with dark flats": https://siril.org/2021/12/enough-with-dark-flats/
- [S3] NINA Flat Wizard: https://nighttime-imaging.eu/docs/master/site/tabs/flatwizard/
- [S3b] NINA sequencer instructions (Trained Dark Exposure): https://nighttime-imaging.eu/docs/master/site/sequencer/advanced/instructions/ (search summary only, not fetched)
- [S4] PixInsight, Master Calibration Frames: https://www.pixinsight.com/tutorials/master-frames/
- [S4b] PixInsight forum, WBPP and Flat Darks (anecdotal, unverified): https://pixinsight.com/forum/index.php?threads/wbpp-and-flat-darks.14020/
- [S5] Player One cooled camera manual 2026 (PDF unreadable by my tool; search summary, unverified): https://player-one-astronomy.com/download/manuals/Professional%20Cooled%20Camera%20Manual%20pptx2026.pdf
- [S6] ZWO ASI2600 pages (search summary, unverified): https://www.zwoastro.com/product/new-asi2600mm-mc-pro/
- [S7] DeepSkyStacker FAQ and Technical Info (search summary, not fetched): http://deepskystacker.free.fr/english/faq.htm , http://deepskystacker.free.fr/english/technical.htm
- [S8] Siril, Synthetic biases (search summary, not fetched): https://siril.org/tutorials/synthetic-biases/

Not found: any Sony IMX571 datasheet, or Player One/ZWO statement, on dark flats or short-exposure bias.
