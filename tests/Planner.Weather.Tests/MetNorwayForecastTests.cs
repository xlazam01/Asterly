using Planner.Weather;
using static Planner.Weather.Tests.Forecast;

namespace Planner.Weather.Tests;

public class MetNorwayForecastTests
{
    [Fact]
    [Trait("Requirement", "COND-006")]
    public void Hourly_steps_become_hourly_conditions_with_all_four_values()
    {
        var json = Json(new Step("2026-10-21T22:00:00Z", Cloud: 12.5, Temperature: 6.3, Humidity: 92.1, Wind: 2.3),
                        new Step("2026-10-21T23:00:00Z", Cloud: 80));

        var hours = MetNorwayForecast.Parse(json).Hours;

        Assert.Equal(2, hours.Count);
        Assert.Equal(new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc), hours[0].HourStartUtc);
        Assert.Equal(12.5, hours[0].CloudCoverPercent);
        Assert.Equal(6.3, hours[0].TemperatureC);
        Assert.Equal(92.1, hours[0].HumidityPercent);
        Assert.Equal(2.3, hours[0].WindSpeedMs);
        Assert.Equal(80, hours[1].CloudCoverPercent);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void The_forecast_keeps_the_time_it_was_issued_so_preflight_can_judge_its_age()
    {
        var snapshot = MetNorwayForecast.Parse(Json(new Step("2026-10-21T22:00:00Z")));

        Assert.Equal(new DateTime(2026, 10, 21, 5, 29, 30, DateTimeKind.Utc), snapshot.IssuedAtUtc);
    }

    [Theory]
    [InlineData("""{"properties":{"timeseries":[{"time":"2026-10-21T22:00:00Z","data":{"instant":{"details":{"cloud_area_fraction":1,"air_temperature":1,"relative_humidity":1,"wind_speed":1}}}}]}}""")]
    [InlineData("""{"properties":{"meta":{"updated_at":"not a time"},"timeseries":[{"time":"2026-10-21T22:00:00Z","data":{"instant":{"details":{"cloud_area_fraction":1,"air_temperature":1,"relative_humidity":1,"wind_speed":1}}}}]}}""")]
    [Trait("Requirement", "PREF-001")]
    public void A_forecast_without_a_usable_issue_time_has_none_and_is_still_read(string json)
    {
        var snapshot = MetNorwayForecast.Parse(json);

        Assert.Null(snapshot.IssuedAtUtc);
        Assert.Single(snapshot.Hours);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void Coarser_steps_are_expanded_to_hourly_entries_holding_the_step_values()
    {
        // The live forecast switches to 6-hour steps after about 60 hours, with an odd 5-hour step in between.
        var json = Json(new Step("2026-10-24T00:00:00Z", Cloud: 20),
                        new Step("2026-10-24T06:00:00Z", Cloud: 90),
                        new Step("2026-10-24T11:00:00Z", Cloud: 40),
                        new Step("2026-10-24T17:00:00Z", Cloud: 60));

        var hours = MetNorwayForecast.Parse(json).Hours;

        Assert.Equal(6 + 5 + 6 + 1, hours.Count);
        Assert.All(hours.Take(6), h => Assert.Equal(20, h.CloudCoverPercent));
        Assert.All(hours.Skip(6).Take(5), h => Assert.Equal(90, h.CloudCoverPercent));
        Assert.All(hours.Skip(11).Take(6), h => Assert.Equal(40, h.CloudCoverPercent));
        Assert.Equal(60, hours[^1].CloudCoverPercent);
        Assert.Equal(new DateTime(2026, 10, 24, 10, 0, 0, DateTimeKind.Utc), hours[10].HourStartUtc);
        Assert.Equal(hours.Select(h => h.HourStartUtc).Distinct().Count(), hours.Count);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void A_long_gap_between_steps_is_left_missing_not_filled_with_held_values()
    {
        var json = Json(new Step("2026-10-24T00:00:00Z", Cloud: 20), new Step("2026-10-24T12:00:00Z", Cloud: 90));

        var hours = MetNorwayForecast.Parse(json).Hours;

        // The first step is held for at most 6 hours; hours 6 to 11 have no forecast. The last step is one hour.
        Assert.Equal(6 + 1, hours.Count);
        Assert.Equal(new DateTime(2026, 10, 24, 5, 0, 0, DateTimeKind.Utc), hours[5].HourStartUtc);
        Assert.Equal(new DateTime(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc), hours[6].HourStartUtc);
    }

    [Theory]
    [InlineData("cloud")]
    [InlineData("temperature")]
    [InlineData("humidity")]
    [InlineData("wind")]
    [Trait("Requirement", "COND-006")]
    public void A_step_missing_a_needed_value_is_an_error_naming_it(string missing)
    {
        var step = missing switch
        {
            "cloud" => new Step("2026-10-21T22:00:00Z", Cloud: null),
            "temperature" => new Step("2026-10-21T22:00:00Z", Temperature: null),
            "humidity" => new Step("2026-10-21T22:00:00Z", Humidity: null),
            _ => new Step("2026-10-21T22:00:00Z", Wind: null),
        };
        var expectedName = missing switch
        {
            "cloud" => "cloud_area_fraction", "temperature" => "air_temperature",
            "humidity" => "relative_humidity", _ => "wind_speed",
        };

        var ex = Assert.Throws<WeatherException>(() => MetNorwayForecast.Parse(Json(step)));

        Assert.Contains(expectedName, ex.Message);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""{"properties":{}}""")]
    [InlineData("""{"properties":{"timeseries":[]}}""")]
    [InlineData("""{"properties":{"timeseries":[null]}}""")]
    [InlineData("""{"properties":{"timeseries":[{"time":"2026-10-21T22:00:00Z","data":null}]}}""")]
    [InlineData("""{"properties":{"timeseries":[{"time":"2026-10-21T22:00:00Z","data":{"instant":[]}}]}}""")]
    [InlineData("""{"properties":{"timeseries":[{"time":"2026-10-21T22:00:00Z","data":{"instant":{"details":null}}}]}}""")]
    [Trait("Requirement", "COND-006")]
    public void A_response_that_is_not_a_forecast_is_an_error(string json)
    {
        Assert.Throws<WeatherException>(() => MetNorwayForecast.Parse(json));
    }

    [Fact]
    [Trait("Requirement", "COND-001")]
    public void Rain_gusts_and_the_dew_point_are_read_when_the_service_gives_them()
    {
        var json = Forecast.Json(
            new Forecast.Step("2026-10-21T22:00:00Z", Precip1h: 0.7, Gust: 13.4, DewPoint: 3.5, Temperature: 5),
            new Forecast.Step("2026-10-21T23:00:00Z"));

        var hours = MetNorwayForecast.Parse(json).Hours;

        Assert.Equal(0.7, hours[0].PrecipitationMm);
        Assert.Equal(13.4, hours[0].GustMs);
        Assert.Equal(3.5, hours[0].DewPointC);
        Assert.Equal(0.0, hours[1].PrecipitationMm);
        Assert.Null(hours[1].GustMs);          // the compact product has no gust and no dew point
        Assert.Null(hours[1].DewPointC);
    }

    [Fact]
    [Trait("Requirement", "COND-001")]
    public void A_six_hour_step_spreads_its_rain_evenly_over_the_hours_it_covers()
    {
        var json = Forecast.Json(
            new Forecast.Step("2026-10-23T00:00:00Z", Precip1h: null, Precip6h: 3.0),
            new Forecast.Step("2026-10-23T06:00:00Z", Precip1h: null, Precip6h: null));

        var hours = MetNorwayForecast.Parse(json).Hours;

        Assert.Equal(7, hours.Count);
        Assert.All(hours.Take(6), h => Assert.Equal(0.5, h.PrecipitationMm));    // 3.0 mm over 6 h
        Assert.Equal(0.0, hours[6].PrecipitationMm);                                // no amount given: not claimed
    }
    [Fact]
    [Trait("Requirement", "COND-005")]
    public void The_cloud_layers_wind_direction_pressure_and_fog_are_kept_for_the_Weather_page()
    {
        var json = Forecast.Json(
            new Forecast.Step("2026-10-21T22:00:00Z", Low: 8, Mid: 83, High: 89, Fog: 0),
            new Forecast.Step("2026-10-21T23:00:00Z"));

        var hours = MetNorwayForecast.Parse(json).Hours;

        // #112: the complete product was already fetched; the meteogram draws these.
        Assert.Equal((8.0, 83.0, 89.0, 0.0), (hours[0].CloudLowPercent, hours[0].CloudMidPercent, hours[0].CloudHighPercent, hours[0].FogPercent));
        Assert.Equal((98.0, 1011.5), (hours[0].WindFromDeg, hours[0].PressureHpa));
        Assert.Null(hours[1].CloudLowPercent);                          // a step without layers has none, never a guess
        Assert.Null(hours[1].FogPercent);
    }
}