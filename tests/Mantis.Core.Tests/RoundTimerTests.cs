using Xunit;

namespace Mantis.Core.Tests;

public sealed class RoundTimerTests
{
    [Fact]
    public void StartsWithFiftyMinutesReady()
    {
        var timer = new RoundTimer(new ManualTimeProvider());

        Assert.Equal(new RoundTimerSnapshot(RoundTimerState.Ready, 50, 3000), timer.Current);
    }

    [Fact]
    public void UsesTheDeadlineWhenUpdatesAreDelayedAndRoundsUpPartialSeconds()
    {
        var clock = new ManualTimeProvider();
        var timer = new RoundTimer(clock);
        timer.Start(5);

        clock.Advance(TimeSpan.FromMilliseconds(85_123));
        timer.Update();
        Assert.Equal(new RoundTimerSnapshot(RoundTimerState.Running, 5, 215), timer.Current);

        clock.Advance(TimeSpan.FromMilliseconds(214_876));
        timer.Update();
        Assert.Equal(1, timer.Current.RemainingSeconds);
        Assert.Equal(RoundTimerState.Running, timer.Current.State);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        timer.Update();
        Assert.Equal(new RoundTimerSnapshot(RoundTimerState.Expired, 5, 0), timer.Current);
    }

    [Fact]
    public void SignalsOneAlarmPerRunEvenWithoutAnObserverWindow()
    {
        var clock = new ManualTimeProvider();
        var timer = new RoundTimer(clock);
        var alarms = 0;
        timer.Expired += () =>
        {
            Assert.Equal(RoundTimerState.Expired, timer.Current.State);
            alarms++;
        };
        timer.Start(1);

        clock.Advance(TimeSpan.FromMinutes(2));
        timer.Update();
        timer.Update();
        Assert.Equal(1, alarms);

        timer.Start(1);
        clock.Advance(TimeSpan.FromMinutes(1));
        timer.Update();
        timer.Update();
        Assert.Equal(2, alarms);
    }

    [Fact]
    public void StopFreezesRemainingTimeAndResetRestoresDuration()
    {
        var clock = new ManualTimeProvider();
        var timer = new RoundTimer(clock);
        timer.Expired += () => throw new InvalidOperationException("Unexpected expiry after stopping.");
        timer.Start(5);
        clock.Advance(TimeSpan.FromSeconds(43));

        timer.Stop();
        clock.Advance(TimeSpan.FromHours(1));
        timer.Update();
        Assert.Equal(new RoundTimerSnapshot(RoundTimerState.Stopped, 5, 257), timer.Current);

        timer.Reset();
        Assert.Equal(new RoundTimerSnapshot(RoundTimerState.Ready, 5, 300), timer.Current);
    }

    [Fact]
    public void ResetDuringRunCancelsTheDeadline()
    {
        var clock = new ManualTimeProvider();
        var timer = new RoundTimer(clock);
        timer.Expired += () => throw new InvalidOperationException("Unexpected expiry after resetting.");
        timer.Start(1);
        timer.Reset();
        clock.Advance(TimeSpan.FromMinutes(1));

        timer.Update();
        Assert.Equal(new RoundTimerSnapshot(RoundTimerState.Ready, 1, 60), timer.Current);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(241)]
    public void RejectsUnsupportedMinutes(int minutes)
    {
        var timer = new RoundTimer(new ManualTimeProvider());
        Assert.Throws<ArgumentOutOfRangeException>(() => timer.Start(minutes));
    }

    [Fact]
    public void AcceptsTheMaximumDuration()
    {
        var timer = new RoundTimer(new ManualTimeProvider());
        timer.Start(240);
        Assert.Equal(new RoundTimerSnapshot(RoundTimerState.Running, 240, 14_400), timer.Current);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan amount) => now += amount;
    }
}
