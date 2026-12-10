using System.Media;
using System.Windows.Threading;
using Mantis.Core;

namespace Mantis.Desktop;

internal sealed class SharedRoundTimer
{
    private readonly RoundTimer timer = new(TimeProvider.System);
    private readonly DispatcherTimer dispatcherTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(200)
    };

    private RoundTimerSnapshot published;

    private SharedRoundTimer()
    {
        published = timer.Current;
        timer.Expired += () => SystemSounds.Exclamation.Play();
        dispatcherTimer.Tick += (_, _) => Refresh();
    }

    // WPF's dispatcher owns the timer independently of the lifetime of any window.
    public static SharedRoundTimer Instance { get; } = new();

    public RoundTimerSnapshot Current => timer.Current;

    public event Action<RoundTimerSnapshot>? Changed;

    public void Start(int minutes)
    {
        timer.Start(minutes);
        Publish();
    }

    public void Stop()
    {
        timer.Stop();
        Publish();
    }

    public void Reset()
    {
        timer.Reset();
        Publish();
    }

    public void Refresh()
    {
        timer.Update();
        Publish();
    }

    private void Publish()
    {
        var snapshot = timer.Current;
        dispatcherTimer.IsEnabled = snapshot.State == RoundTimerState.Running;
        if (snapshot == published)
            return;

        published = snapshot;
        Changed?.Invoke(snapshot);
    }
}
