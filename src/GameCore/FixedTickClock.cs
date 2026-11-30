namespace LineCs.GameCore;

public readonly record struct TickAdvance(int ExecutedTicks, long DroppedTicks);

// Integral accumulation is exact for 60 Hz even though one TimeSpan tick cannot express 1/60 s.
public sealed class FixedTickClock
{
    public const int TicksPerSecond = 60;
    private readonly int maxCatchUpTicks;
    private long remainder;

    public FixedTickClock(int maxCatchUpTicks = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCatchUpTicks);
        this.maxCatchUpTicks = maxCatchUpTicks;
    }

    public void Reset() => remainder = 0;

    public TickAdvance Advance(TimeSpan elapsed, Action step)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentOutOfRangeException.ThrowIfNegative(elapsed.Ticks);
        var units = (Int128)elapsed.Ticks * TicksPerSecond + remainder;
        long due = (long)(units / TimeSpan.TicksPerSecond);
        remainder = (long)(units % TimeSpan.TicksPerSecond);
        int count = (int)Math.Min(due, maxCatchUpTicks);
        for (int i = 0; i < count; i++)
            step();
        return new TickAdvance(count, due - count);
    }
}
