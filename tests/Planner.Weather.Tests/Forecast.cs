using System.Globalization;

namespace Planner.Weather.Tests;

/// <summary>Builds MET Norway locationforecast 2.0 "compact" or "complete" JSON in the shape the live service returns.</summary>
public static class Forecast
{
    public sealed record Step(
        string TimeUtc, double? Cloud = 10, double? Temperature = 5, double? Humidity = 70, double? Wind = 3,
        double? Precip1h = 0.0, double? Precip6h = null, double? Gust = null, double? DewPoint = null,
        double? Low = null, double? Mid = null, double? High = null, double? Fog = null);

    public static string Json(params Step[] steps) =>
        "{\"type\":\"Feature\",\"geometry\":{\"type\":\"Point\",\"coordinates\":[14.4378,50.0755,250]},"
        + "\"properties\":{\"meta\":{\"updated_at\":\"2026-10-21T05:29:30Z\"},\"timeseries\":["
        + string.Join(",", steps.Select(Entry))
        + "]}}";

    private static string Entry(Step s)
    {
        static string Field(string name, double? value) =>
            value is null ? "" : "\"" + name + "\":" + value.Value.ToString(CultureInfo.InvariantCulture) + ",";

        var details = (Field("air_pressure_at_sea_level", 1011.5) + Field("air_temperature", s.Temperature)
            + Field("cloud_area_fraction", s.Cloud) + Field("relative_humidity", s.Humidity)
            + Field("wind_from_direction", 98) + Field("wind_speed", s.Wind)
            + Field("wind_speed_of_gust", s.Gust) + Field("dew_point_temperature", s.DewPoint)
            + Field("cloud_area_fraction_low", s.Low) + Field("cloud_area_fraction_medium", s.Mid) + Field("cloud_area_fraction_high", s.High)
            + Field("fog_area_fraction", s.Fog)).TrimEnd(',');

        static string Block(string name, double? amount) => amount is null
            ? ""
            : ",\"" + name + "\":{\"summary\":{\"symbol_code\":\"clearsky_night\"},\"details\":{\"precipitation_amount\":"
                + amount.Value.ToString(CultureInfo.InvariantCulture) + "}}";

        return "{\"time\":\"" + s.TimeUtc + "\",\"data\":{\"instant\":{\"details\":{" + details + "}}"
            + Block("next_1_hours", s.Precip1h) + Block("next_6_hours", s.Precip6h) + "}}";
    }
}
