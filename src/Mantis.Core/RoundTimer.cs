namespace Mantis.Core;

public enum RoundTimerState
{
    Ready,
    Running,
    Stopped,
    Expired
}

public readonly record struct RoundTimerSnapshot(RoundTimerState State, int DurationMinutes, int RemainingSeconds);

public sealed class RoundTimer(TimeProvider timeProvider)
{
    public const int DefaultDurationMinutes = 50;
    public const int MaximumDurationMinutes = 240;

    private DateTimeOffset deadline;

    public event Action? Expired;

    public RoundTimerSnapshot Current { get; private set; } =
        new(RoundTimerState.Ready, DefaultDurationMinutes, DefaultDurationMinutes * 60);

    public static bool IsValidDuration(int minutes) => minutes is >= 1 and <= MaximumDurationMinutes;

    public void Start(int minutes)
    {
        if (!IsValidDuration(minutes))
            throw new ArgumentOutOfRangeException(nameof(minutes));

        Update();
        deadline = timeProvider.GetUtcNow().AddMinutes(minutes);
        Current = new RoundTimerSnapshot(RoundTimerState.Running, minutes, minutes * 60);
    }

    public void Stop()
    {
        Update();
        if (Current.State == RoundTimerState.Running)
            Current = Current with { State = RoundTimerState.Stopped };
    }

    public void Reset()
    {
        Update();
        Current = new RoundTimerSnapshot(RoundTimerState.Ready, Current.DurationMinutes, Current.DurationMinutes * 60);
    }

    public void Update()
    {
        if (Current.State != RoundTimerState.Running)
            return;

        var remaining = deadline - timeProvider.GetUtcNow();
        if (remaining > TimeSpan.Zero)
        {
            Current = Current with { RemainingSeconds = (int)Math.Ceiling(remaining.TotalSeconds) };
            return;
        }

        Current = Current with { State = RoundTimerState.Expired, RemainingSeconds = 0 };
        Expired?.Invoke();
    }
}
