# Imaging modes by object type

Decided 2026-10-21 for ticket #25 (PICK-004). A candidate's recommended imaging mode comes from its OpenNGC object type. A Project can override it or mark it "both" (PICK-005). Counts are from OpenNGC release v20260501.

| OpenNGC type | Objects | Mode | Why |
|---|---|---|---|
| G, GPair, GTrpl, GGroup | 10 791 | Broadband | Starlight continuum; no useful Hα/OIII |
| OCl, GCl, *Ass | 935 | Broadband | Stars; filters only dim them |
| RfN | 38 | Broadband | Scattered starlight; narrowband loses it |
| DrkN | 2 | Broadband | Silhouette against star fields |
| HII, EmN | 91 | Narrowband | Hα/OIII/SII |
| SNR | 11 | Narrowband | Strong Hα/OIII/SII |
| PN | 130 | Narrowband | OIII/Hα dominate |
| Neb | 94 | Narrowband | Mostly emission (Eagle, California, Rosette A) |
| Cl+N | 67 | Narrowband | Mostly embedded emission (M42, Cocoon) |

Types that are not candidates: `*`, `**`, `Dup`, `Other`, `NonEx`, `Nova`.

## Candidates (DATA-012, owner's decision 2026-11-02, #246 settling #247 and #242)

Of the 12 159 OpenNGC objects of the types above, only these are Pick candidates (Pick, Today, Season and the CLI all plan the same list):

- **Named**: OpenNGC has a common name or a Messier number, or `catalogue/common-names.csv` or `catalogue/name-corrections.csv` names it.
- **Listed**: Messier (the `M` column); Caldwell (a `C nnn` identifier, or an addendum row named `Cnnn`); Sharpless (an `SH 2-nnn` identifier); Lynds Bright Nebulae of brightness class 1 to 3. OpenNGC gives the LBN number but not Lynds' class (1 brightest to 6 faintest), so `catalogue/lbn-brightness.csv` (`id,lbn,brightness`) holds it for the 91 objects OpenNGC cross-identifies, from the HEASARC copy of Lynds (1965) (table `lbn`); where an object has two LBN numbers the brighter class is used. Class 4 and fainter are the faint Taurus dust patches (IC0360 is LBN 786, class 4); a named class-4 nebula such as NGC7000 stays by its name.
- **Bright**: V magnitude 11.0 or brighter (B where OpenNGC has no V), `CandidateFilter.MagnitudeLimit`. 11.0 keeps the bright galaxies a 100 mm refractor frames well (NGC 4088, NGC 3079, NGC 5907 at 10.4 to 10.7) and drops IC2067 (11.5, a star caught in a faint nebula). At 10 the list loses NGC 4088-class galaxies; at 12 it doubles to about 1 800, mostly galaxies under 3′.
- **Kept**: every favourite and every Project target, whatever the rules above say.

Two kinds are left out even when bright, so that one object is not listed twice:

- **Parts**: `catalogue/part-of.csv` (`id,partOf,source`) lists objects that are one part of another (the cluster inside the Monkey Head, Rosette A and B, M43, the Pleiades nebulae, h and chi Persei, M51's companion). Both identifiers must be in the catalogue and a whole cannot itself be a part. Every row names its source.
- **Inside a galaxy** (#242): an object that is not a galaxy and whose centre lies within half the major axis of a galaxy (an HII region, star cloud or cluster of M33, M101 or the Magellanic Clouds) is part of that galaxy and not a candidate of its own, unless it is named or listed (the Tarantula Nebula stays). North of −35° every such region (NGC2404 in NGC2403, NGC604 in M33, the M101 regions) is already left out as unnamed and faint; the rule keeps it that way if the magnitude data change.

Counts for OpenNGC v20260501: 922 candidates plus the Moon. Left out: 10 499 fainter than 11.0, 639 unnamed and unlisted without a magnitude, 71 inside a galaxy (all in the Magellanic Clouds), 28 parts. Unknown-size objects that remain keep the neutral framing fit 0.5 (#247); the Score is unchanged.

## Overrides (editable file, one row per object)

`Neb` and `Cl+N` lump emission and reflection nebulae together, so a short override list corrects known cases. It lives in `catalogue/mode-overrides.csv` and can be extended by the owner.

OpenNGC leaves some well-known objects without a common name (IC1805, IC1848, NGC0281 and others). `catalogue/common-names.csv` (`id,name`) names them; it only fills an empty name, so OpenNGC's own names stay, and an identifier that is not in the catalogue is reported (#91).

A wrong OpenNGC name is replaced through `catalogue/name-corrections.csv` (`id,name,source`, #241). The name replaces the whole display name (for a Messier object, include the M number). Every row names its source. OpenNGC calls IC0434 "Flame Nebula"; the Flame is NGC2024, which OpenNGC leaves unnamed, so the file renames IC0434 to "Horsehead Nebula region" and names NGC2024 "Flame Nebula".

OpenNGC gives some well-known nebulae the size of one part only (the cluster or the bright core), so they get a framing fit far too good for their real size. `catalogue/size-overrides.csv` (`id,majorArcmin,minorArcmin,positionAngle,source`, #240) replaces the size for the listed objects; an empty position angle means none. Every row names its source: the Sharpless (1959) diameter, or the Lynds (1965) LBN dimensions where they give both axes. A Sharpless diameter is used for both axes. Values were taken from the HEASARC copies of both catalogues (tables `hiiregion` and `lbn`), surveyed against every OpenNGC emission, reflection and Cl+N object north of −35°, and only sizes that are clearly one component are listed:

| Object | OpenNGC | Override | Source |
|---|---|---|---|
| IC1396 Elephant's Trunk | 14′ × 4′ (cluster) | 170′ × 170′ | Sh2-131 |
| IC1805 Heart | 60′ × 60′ (core) | 150′ × 150′ | Sh2-190 |
| IC1848 Soul | 40′ × 10′ (core) | 120′ × 120′ | Sh2-199 |
| NGC7822 | 20′ × 4′ (ridge) | 180′ × 180′ | Sh2-171 |
| NGC2175 | 5.4′ (cluster) | 40′ × 30′ | LBN 854, Sh2-252 |
| NGC6618 M17 | 12.6′ (bar) | 40′ × 30′ | LBN 60, Sh2-45 |
| NGC6823 | 6′ (cluster) | 40′ × 30′ | LBN 135, Sh2-86 |

All the correction files sit beside the OpenNGC folder, so OpenNGC's own files stay unchanged; an identifier that is not in the catalogue is an error naming the file.

| Object | Name | Mode | Reason |
|---|---|---|---|
| NGC1435 | Merope Nebula | Broadband | Reflection |
| IC4604 | rho Oph Nebula | Broadband | Mostly reflection |
| NGC1977 | Running Man | Broadband | Mostly reflection |
| B033 | Horsehead | Narrowband | Dark nebula, shot in Hα against IC434 |

## Moon as a target

The Moon is a built-in candidate in v1 (broadband), using its real position rather than fixed coordinates. It is never blocked by itself (PICK-002).
