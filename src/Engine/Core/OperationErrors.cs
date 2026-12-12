namespace HikariHopper.Core;

/// <summary>The exception types the Python port caught as <c>OSError</c>/<c>ValueError</c>/<c>RuntimeError</c>.</summary>
internal static class OperationErrors
{
    public static bool IsExpected(Exception error) => error is IOException or UnauthorizedAccessException
        or ArgumentException or InvalidDataException or InvalidOperationException or NotSupportedException
        or FormatException or OverflowException or KeyNotFoundException;
}
