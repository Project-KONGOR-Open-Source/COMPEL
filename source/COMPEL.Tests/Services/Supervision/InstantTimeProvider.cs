namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     A time provider whose timers fire once, at once, and move its clock on by their due time, so a bounded wait runs to its end without the time passing.
/// </summary>
internal sealed class InstantTimeProvider : TimeProvider
{
    private long timestamp;

    /// <summary>
    ///     How far the timers have moved the clock on.
    /// </summary>
    public TimeSpan Elapsed => TimeSpan.FromTicks(timestamp);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => timestamp;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        timestamp += dueTime.Ticks;

        callback(state);

        return new FiredTimer();
    }

    private sealed class FiredTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => false;

        public void Dispose() { }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
