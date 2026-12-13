using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Mantis.Core;
using Microsoft.Win32;

namespace Mantis.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel model = new();
    private readonly SharedRoundTimer timer = SharedRoundTimer.Instance;
    private RoundTimerSnapshot? previousTimer;

    public MainWindow()
    {
        InitializeComponent();
#if MANTIS_RATING_TEST
        Title += " — COLLAUDO CLASSIFICA LOCALE";
        TestModeBanner.Visibility = Visibility.Visible;
#endif
        DataContext = model;
        timer.Changed += RenderTimer;
        Closed += (_, _) => timer.Changed -= RenderTimer;
    }

    private void ShowDashboard(object sender, RoutedEventArgs e) => ShowPage(DashboardPage);
    private void ShowTournaments(object sender, RoutedEventArgs e)
    {
        TournamentList.SelectedItem = null;
        ShowPage(TournamentListPage);
    }
    private void ShowArchive(object sender, RoutedEventArgs e) => ShowPage(ArchivePage);

    private void ShowPage(UIElement page)
    {
        DashboardPage.Visibility = page == DashboardPage ? Visibility.Visible : Visibility.Collapsed;
        TournamentListPage.Visibility = page == TournamentListPage ? Visibility.Visible : Visibility.Collapsed;
        TournamentPage.Visibility = page == TournamentPage ? Visibility.Visible : Visibility.Collapsed;
        ArchivePage.Visibility = page == ArchivePage ? Visibility.Visible : Visibility.Collapsed;
        TimerPage.Visibility = page == TimerPage ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowTimerPage()
    {
        TimerTournamentName.Text = model.Current?.Tournament.Name ?? "Nessun torneo selezionato";
        TimerReturnButton.Content = model.HasTournament ? "Torna al torneo" : "Torna a Home";
        AutomationProperties.SetName(TimerReturnButton, TimerReturnButton.Content.ToString());
        ShowPage(TimerPage);
        WindowState = WindowState.Maximized;
        timer.Refresh();
        RenderTimer(timer.Current);
        if (timer.Current.State == RoundTimerState.Running)
            TimerStopButton.Focus();
        else
            FocusTimerDuration();
    }

    private void ReturnFromTimer(object sender, RoutedEventArgs e)
    {
        ShowPage(model.HasTournament ? TournamentPage : DashboardPage);
    }

    private void RenderTimer(RoundTimerSnapshot snapshot)
    {
        var time = TimeSpan.FromSeconds(snapshot.RemainingSeconds);
        TimerRemaining.Text = time.ToString(time.TotalHours >= 1 ? @"hh\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture);
        AutomationProperties.SetName(TimerRemaining, $"Tempo rimanente {TimerRemaining.Text}");

        var running = snapshot.State == RoundTimerState.Running;
        var stateChanged = previousTimer?.State != snapshot.State;
        if (previousTimer?.DurationMinutes != snapshot.DurationMinutes ||
            stateChanged && snapshot.State is RoundTimerState.Ready or RoundTimerState.Running)
            TimerDurationBox.Text = snapshot.DurationMinutes.ToString(CultureInfo.CurrentCulture);
        if (stateChanged)
        {
            string message = snapshot.State switch
            {
                RoundTimerState.Running => "Timer in corso",
                RoundTimerState.Stopped => "Timer fermato",
                RoundTimerState.Expired => "Tempo scaduto",
                _ => "Timer pronto"
            };
            TimerStateLabel.Text = message;
            UIElementAutomationPeer.CreatePeerForElement(TimerStateLabel)?
                .RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        TimerDurationBox.IsEnabled = TimerPresets.IsEnabled = TimerStartButton.IsEnabled = !running;
        TimerStopButton.IsEnabled = running;
        TimerResetButton.IsEnabled = snapshot.State != RoundTimerState.Ready;
        previousTimer = snapshot;
    }

    private void StartTimer(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(TimerDurationBox.Text, out var minutes) || !RoundTimer.IsValidDuration(minutes))
        {
            SetTimerDurationError(
                $"Inserisci una durata intera tra 1 e {RoundTimer.MaximumDurationMinutes} minuti.");
            FocusTimerDuration();
            return;
        }

        timer.Start(minutes);
        TimerStopButton.Focus();
    }

    private void StopTimer(object sender, RoutedEventArgs e)
    {
        timer.Stop();
        TimerStartButton.Focus();
    }

    private void ResetTimer(object sender, RoutedEventArgs e)
    {
        timer.Reset();
        TimerStartButton.Focus();
    }

    private void UseFiveMinutes(object sender, RoutedEventArgs e) => SetTimerDuration(5);

    private void UseFiftyMinutes(object sender, RoutedEventArgs e) =>
        SetTimerDuration(RoundTimer.DefaultDurationMinutes);

    private void SetTimerDuration(int minutes)
    {
        TimerDurationBox.Text = minutes.ToString(CultureInfo.CurrentCulture);
        FocusTimerDuration();
    }

    private void FocusTimerDuration()
    {
        TimerDurationBox.Focus();
        TimerDurationBox.SelectAll();
    }

    private void ClearTimerDurationError(object sender, TextChangedEventArgs e)
    {
        if (TimerDurationError is not null)
            SetTimerDurationError(string.Empty);
    }

    private void SetTimerDurationError(string message)
    {
        TimerDurationError.Text = message;
        if (message.Length > 0)
            UIElementAutomationPeer.CreatePeerForElement(TimerDurationError)?
                .RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private async void LoadProfile(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadProfile;
        await model.LoadProfileAsync();
    }

    private async void ImportArchive(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importa un archivio Mantis 2.0 chiuso o un backup SQLite",
            Filter = "Archivi SQLite|*.db;*.sqlite;*.sqlite3|Tutti i file|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            await model.ImportAsync(dialog.FileName);
    }

    private async void OpenArchive(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Apri un archivio del profilo nativo",
            InitialDirectory = model.ProfileDirectory,
            Filter = "Archivi Mantis|*.db",
        };
        if (dialog.ShowDialog(this) == true)
            await model.OpenArchiveAsync(dialog.FileName);
    }

    private async void ExportArchive(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Esporta un backup compatibile con Mantis 2.0.6",
            Filter = "Archivio Mantis|*.db",
            DefaultExt = ".db",
            FileName = $"mantis-{DateTime.Now:yyyyMMdd-HHmmss}.db",
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) == true)
            await model.ExportAsync(dialog.FileName);
    }

    private async void ManageTournamentFromList(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: TournamentSummary selected })
            await NavigateToTournamentAsync(selected);
    }

    private async void DeleteTournamentFromList(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TournamentSummary selected })
            return;
        var confirmation = MessageBox.Show(this,
            $"Eliminare il torneo {selected.Name}? Tutti gli iscritti, match, standings e snapshot verranno rimossi.",
            "Elimina torneo", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes)
            return;
        await model.DeleteTournamentAsync(selected.Id);
        TournamentList.SelectedItem = null;
    }

    private void PreviousTournamentPage(object sender, RoutedEventArgs e) => model.MoveTournamentPage(-1);
    private void NextTournamentPage(object sender, RoutedEventArgs e) => model.MoveTournamentPage(1);

    private async void OpenTournamentOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || TournamentList.SelectedItem is not TournamentSummary selected)
            return;
        e.Handled = true;
        await NavigateToTournamentAsync(selected);
    }

    private async Task NavigateToTournamentAsync(TournamentSummary selected)
    {
        try
        {
            await model.OpenTournamentAsync(selected.Id);
            ShowPage(TournamentPage);
        }
        catch (Exception error) when (TournamentWindow.IsOperationError(error))
        {
            ShowError(error);
        }
    }

    private async void ToggleFirstDrop(object sender, RoutedEventArgs e) => await model.ToggleDropAsync(first: true);
    private async void ToggleSecondDrop(object sender, RoutedEventArgs e) => await model.ToggleDropAsync(first: false);

    private async void SaveFirstWinner(object sender, RoutedEventArgs e) => await SaveWinner(first: true);
    private async void SaveSecondWinner(object sender, RoutedEventArgs e) => await SaveWinner(first: false);

    private async Task SaveWinner(bool first)
    {
        var match = model.SelectedMatch;
        if (match is null || !model.CanRecord)
            return;

        string? winner = first ? match.Player1 : match.Player2;
        if (MessageBox.Show(this, $"Registrare la vittoria di {winner}?",
                "Risultato Swiss", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.RecordWinnerAsync(first);
    }
}
