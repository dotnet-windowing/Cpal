namespace Cpal;

public readonly record struct StreamInstant : IComparable<StreamInstant>
{
    private const ulong NanosPerSecondU64 = 1_000_000_000;
    private const int NanosPerTick = 100;
    private static readonly UInt128 NanosPerSecond = NanosPerSecondU64;

    public static readonly StreamInstant Zero = new(0, 0);

    public StreamInstant(ulong secs, uint nanos)
    {
        var carry = nanos / NanosPerSecondU64;
        Secs = checked(secs + carry);
        Nanos = (uint)(nanos % NanosPerSecondU64);
    }

    public ulong Secs { get; }

    public uint Nanos { get; }

    public TimeSpan? CheckedDurationSince(StreamInstant earlier)
    {
        if (CompareTo(earlier) < 0)
        {
            return null;
        }

        var delta = AsNanos() - earlier.AsNanos();
        var ticks = delta / NanosPerTick;

        if (ticks > long.MaxValue)
        {
            return null;
        }

        return TimeSpan.FromTicks((long)ticks);
    }

    public TimeSpan SaturatingDurationSince(StreamInstant earlier)
    {
        return CheckedDurationSince(earlier) ?? TimeSpan.Zero;
    }

    public TimeSpan DurationSince(StreamInstant earlier)
    {
        return SaturatingDurationSince(earlier);
    }

    public StreamInstant? CheckedAdd(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            return CheckedSub(-duration);
        }

        var total = AsNanos() + (UInt128)duration.Ticks * NanosPerTick;
        var secs = total / NanosPerSecond;

        if (secs > ulong.MaxValue)
        {
            return null;
        }

        return new StreamInstant((ulong)secs, (uint)(total % NanosPerSecond));
    }

    public StreamInstant? CheckedSub(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            return CheckedAdd(-duration);
        }

        var delta = (UInt128)duration.Ticks * NanosPerTick;
        var total = AsNanos();

        if (delta > total)
        {
            return null;
        }

        total -= delta;
        return new StreamInstant((ulong)(total / NanosPerSecond), (uint)(total % NanosPerSecond));
    }

    public UInt128 AsNanos()
    {
        return (UInt128)Secs * NanosPerSecond + Nanos;
    }

    public static StreamInstant FromNanos(ulong nanos)
    {
        return new StreamInstant(nanos / NanosPerSecondU64, (uint)(nanos % NanosPerSecondU64));
    }

    public static StreamInstant FromMillis(ulong millis)
    {
        return new StreamInstant(millis / 1_000, (uint)(millis % 1_000 * 1_000_000));
    }

    public static StreamInstant FromMicros(ulong micros)
    {
        return new StreamInstant(micros / 1_000_000, (uint)(micros % 1_000_000 * 1_000));
    }

    public static StreamInstant FromSecsF64(double secs)
    {
        if (secs < 0.0 || double.IsNaN(secs) || double.IsInfinity(secs))
        {
            throw new ArgumentOutOfRangeException(nameof(secs), secs, "StreamInstant seconds must be finite and non-negative.");
        }

        var nanos = Math.Round(secs * NanosPerSecondU64);
        var wholeSeconds = nanos / NanosPerSecondU64;

        if (wholeSeconds > ulong.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(secs), secs, "StreamInstant seconds value is too large.");
        }

        return new StreamInstant((ulong)wholeSeconds, (uint)(nanos % NanosPerSecondU64));
    }

    public int CompareTo(StreamInstant other)
    {
        var secsComparison = Secs.CompareTo(other.Secs);
        return secsComparison != 0 ? secsComparison : Nanos.CompareTo(other.Nanos);
    }

    public static bool operator <(StreamInstant left, StreamInstant right)
    {
        return left.CompareTo(right) < 0;
    }

    public static bool operator >(StreamInstant left, StreamInstant right)
    {
        return left.CompareTo(right) > 0;
    }

    public static bool operator <=(StreamInstant left, StreamInstant right)
    {
        return left.CompareTo(right) <= 0;
    }

    public static bool operator >=(StreamInstant left, StreamInstant right)
    {
        return left.CompareTo(right) >= 0;
    }

    public static StreamInstant operator +(StreamInstant instant, TimeSpan duration)
    {
        return instant.CheckedAdd(duration)
            ?? throw new OverflowException("Overflow when adding duration to stream instant.");
    }

    public static StreamInstant operator -(StreamInstant instant, TimeSpan duration)
    {
        return instant.CheckedSub(duration)
            ?? throw new OverflowException("Underflow when subtracting duration from stream instant.");
    }

    public static TimeSpan operator -(StreamInstant later, StreamInstant earlier)
    {
        return later.SaturatingDurationSince(earlier);
    }
}

public readonly record struct InputStreamTimestamp(StreamInstant Callback, StreamInstant Capture);

public readonly record struct OutputStreamTimestamp(StreamInstant Callback, StreamInstant Playback);

public readonly record struct InputCallbackInfo(InputStreamTimestamp Timestamp);

public readonly record struct OutputCallbackInfo(OutputStreamTimestamp Timestamp);
