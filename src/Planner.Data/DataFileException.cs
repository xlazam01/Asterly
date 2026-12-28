namespace Planner.Data;

/// <summary>A data file cannot be used; the message says what is wrong and, where known, in which file.</summary>
public sealed class DataFileException : Exception
{
    public DataFileException(string message) : base(message) { }
}
