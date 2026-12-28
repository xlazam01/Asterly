namespace Planner.Weather;

/// <summary>A forecast could not be fetched or understood. The adapter turns it into "no snapshot" plus a message.</summary>
public sealed class WeatherException : Exception
{
    public WeatherException(string message) : base(message) { }

    public WeatherException(string message, Exception inner) : base(message, inner) { }
}
