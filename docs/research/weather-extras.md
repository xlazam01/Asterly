# Weather extras: rain, dew, gusts and seeing

Checked 2026-10-21 against the providers' own documentation. This is the basis for the open decisions in the issue "Weather: rain, dew, gusts and astronomical seeing".

## MET Norway locationforecast 2.0 (already used)

Source: https://docs.api.met.no/doc/locationforecast/datamodel and https://api.met.no/weatherapi/locationforecast/2.0/documentation

- The app now reads the `compact` product (`MetNorwayClient`): total cloud cover, temperature, humidity, wind speed, and `precipitation_amount` in the `next_1_hours` / `next_6_hours` blocks (the current parser does not read precipitation yet).
- The `complete` product adds, in the `instant` block: `wind_speed_of_gust`, `dew_point_temperature`, `fog_area_fraction`, and low/medium/high cloud layers. Gust and fog are not available beyond about 60 hours.
- The forecast horizon is nine days. The service has no astronomical seeing or transparency.
- Same terms and User-Agent rules as today; `complete` is a larger response from the same endpoint family.

## 7Timer! ASTRO

Source: http://www.7timer.info/doc.php?lang=en

- Machine-readable: `http://www.7timer.info/bin/api.pl?lon=..&lat=..&product=astro&output=json` (plain HTTP in the documentation; the same address answers over HTTPS, which Asterly uses since 2026-12-28). No API key.
- Gives cloud cover (9 levels), astronomical seeing (8 levels, below 0.5 to above 2.5 arcseconds), transparency (8 levels), lifted index, 10 m wind (8 levels), temperature, humidity warnings, rain/snow chances. Forecast range 3 days; updated four times a day. The time step of ASTRO is not stated in the documentation.
- Free for non-commercial use. No licence name, rate limit or attribution requirement is stated; the author asks developers to tell them when the data is used. No warranty.
- Sends the Site's coordinates (rounded to 0.001 degrees) to a third party, so it would be opt-in like the MET Norway forecast.
- Not checked: Meteoblue (seeing index, paid key), Astrospheric (API key); no primary-source reading done for them.

## meteoblue seeing (checked 2026-10-21)

Sources: https://www.meteoblue.com/en/weather/outdoorsports/seeing/prague_czechia_3067696 and meteoblue's Free Weather API pages.

- The Prague seeing page is a web page: hourly seeing in arcseconds, two seeing indexes (1 poor to 5 excellent), jet stream speed, bad layers, cloud layers. "Limited 3 days"; a paid point+ plan gives 7 days. The page states no terms for use of its data in other applications.
- Meteoblue's free API is for non-commercial projects, with an allowance of calls. I found no confirmation that the astronomy seeing package is in the free API, and the figures on its pages for the free allowance conflict. Scraping the web page is not an option.
- Position: a meteoblue source would need an API key and a written confirmation that the seeing package is available to us. Until then it is not usable.

Rechecked 2026-11-16 (business.meteoblue.com/pricing, /products/weather-apis/free-weather-api, and the Forecast API package catalogue at my.meteoblue.com/packages/redoc):

- The Forecast API has a `seeing-1h` package: `seeing_arcsec`, two seeing indexes (`seeing1`, `seeing2`) with colours, `jetstream`, bad layers (bottom, top, gradient), zenith angle and visible planets.
- It is not in the Free API, whose packages are Basic, Agro, Wind, Clouds, Solar, PV Pro, Air, Trend and Air Quality (10 M credits, about 2,500 calls, for one year). Prepaid credits unlock all packages; the per-call price of `seeing` was not published on those pages. Enterprise plans start at 100 EUR a month; the Premium Weather API at 2,400 EUR a year.
- Owner decision (#65): parked. No key is bought; 7Timer! stays the only seeing source. Reopen if a key with the seeing package becomes available; the key would then live in Credentials only.

## 7Timer! ASTRO as built (2026-10-22)

A live request (api.pl, product=astro, output=json) showed a point every 3 hours with `timepoint` in hours after `init` (a UTC model run time written yyyyMMddHH), and `seeing`, `transparency`, `cloudcover` and `lifted_index` as whole levels. The documentation does not say whether a point is the start, the middle or the end of its 3 hours; Jasno takes it as the middle, so a block runs from 1.5 h before to 1.5 h after the point. If this is wrong the seeing ring is out by at most 1.5 hours. Cached for 3 hours (the service updates four times a day). The decision to use it as the first seeing source was taken by the owner; a meteoblue source can replace it behind `ISeeingSource` later.
