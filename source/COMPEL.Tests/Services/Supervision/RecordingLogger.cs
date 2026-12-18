namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Records the level and the message of every line logged to it, for the tests that check what is logged.
/// </summary>
internal class RecordingLogger : ILogger
{
    public List<(Microsoft.Extensions.Logging.LogLevel Level, string Message)> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add((logLevel, formatter(state, exception)));
}

/// <summary>
///     A <see cref="RecordingLogger"/> for the classes that take a logger of their own category.
/// </summary>
internal sealed class RecordingLogger<TCategoryName> : RecordingLogger, ILogger<TCategoryName>
{
}
