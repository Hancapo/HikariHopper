namespace HikariHopper.Core;

/// <summary>
/// What a file operation is expected to fail with, which is told to the user: the exception types the Python port caught
/// as <c>OSError</c>/<c>ValueError</c>/<c>RuntimeError</c>, and the game libraries' refusal to write what isn't valid.
/// </summary>
internal static class OperationErrors
{
    public static bool IsExpected(Exception error) => error is IOException or UnauthorizedAccessException
        or ArgumentException or InvalidDataException or InvalidOperationException or NotSupportedException
        or FormatException or OverflowException or KeyNotFoundException or CommonFury.ValidationException;
}
