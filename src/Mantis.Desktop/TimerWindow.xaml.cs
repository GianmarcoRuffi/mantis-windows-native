using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Mantis.Core;

namespace Mantis.Desktop;

public partial class TimerWindow : Window
{
    private readonly SharedRoundTimer timer = SharedRoundTimer.Instance;
    private RoundTimerSnapshot? previous;

    public TimerWindow() => InitializeComponent();

    private void OpenTimer(object sender, RoutedEventArgs args)
    {
        timer.Refresh();
        timer.Changed += Render;
        Render(timer.Current);
        if (timer.Current.State == RoundTimerState.Running)
            StopButton.Focus();
        else
            FocusDuration();
    }

    private void CloseTimer(object? sender, EventArgs args) => timer.Changed -= Render;

    private void Render(RoundTimerSnapshot snapshot)
    {
        var time = TimeSpan.FromSeconds(snapshot.RemainingSeconds);
        Remaining.Text = time.ToString(time.TotalHours >= 1 ? @"hh\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture);
        AutomationProperties.SetName(Remaining, $"Tempo rimanente {Remaining.Text}");

        var running = snapshot.State == RoundTimerState.Running;
        var stateChanged = previous?.State != snapshot.State;
        if (previous?.DurationMinutes != snapshot.DurationMinutes ||
            stateChanged && snapshot.State is RoundTimerState.Ready or RoundTimerState.Running)
            DurationBox.Text = snapshot.DurationMinutes.ToString(CultureInfo.CurrentCulture);
        if (stateChanged)
        {
            SetLiveMessage(StateLabel, snapshot.State switch
            {
                RoundTimerState.Running => "Timer in corso",
                RoundTimerState.Stopped => "Timer fermato",
                RoundTimerState.Expired => "Tempo scaduto",
                _ => "Timer pronto"
            });
        }

        DurationBox.IsEnabled = Presets.IsEnabled = StartButton.IsEnabled = !running;
        StopButton.IsEnabled = running;
        ResetButton.IsEnabled = snapshot.State != RoundTimerState.Ready;
        previous = snapshot;
    }

    private void StartTimer(object sender, RoutedEventArgs args)
    {
        if (!int.TryParse(DurationBox.Text, out var minutes) || !RoundTimer.IsValidDuration(minutes))
        {
            SetLiveMessage(DurationError, $"Inserisci una durata intera tra 1 e {RoundTimer.MaximumDurationMinutes} minuti.");
            FocusDuration();
            return;
        }

        timer.Start(minutes);
        StopButton.Focus();
    }

    private void StopTimer(object sender, RoutedEventArgs args)
    {
        timer.Stop();
        StartButton.Focus();
    }

    private void ResetTimer(object sender, RoutedEventArgs args)
    {
        timer.Reset();
        StartButton.Focus();
    }

    private void UseFiveMinutes(object sender, RoutedEventArgs args) => SetDuration(5);

    private void UseFiftyMinutes(object sender, RoutedEventArgs args) => SetDuration(RoundTimer.DefaultDurationMinutes);

    private void SetDuration(int minutes)
    {
        DurationBox.Text = minutes.ToString(CultureInfo.CurrentCulture);
        FocusDuration();
    }

    private void FocusDuration()
    {
        DurationBox.Focus();
        DurationBox.SelectAll();
    }

    private void ClearDurationError(object sender, TextChangedEventArgs args)
    {
        if (DurationError is not null)
            DurationError.Text = string.Empty;
    }

    private void CloseWindow(object sender, RoutedEventArgs args) => Close();

    private static void SetLiveMessage(TextBlock target, string message)
    {
        target.Text = message;
        UIElementAutomationPeer.CreatePeerForElement(target)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
