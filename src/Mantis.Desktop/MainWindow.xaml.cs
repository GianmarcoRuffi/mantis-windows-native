using System.IO;
using System.Windows;
using System.Windows.Controls;
using Mantis.Core;
using Microsoft.Win32;

namespace Mantis.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel model = new();

    public MainWindow()
    {
        InitializeComponent();
#if MANTIS_RATING_TEST
        Title += " — COLLAUDO CLASSIFICA LOCALE";
        TestModeBanner.Visibility = Visibility.Visible;
#endif
        DataContext = model;
    }

    private void ShowDashboard(object sender, RoutedEventArgs e) => ShowPage(DashboardPage);
    private void ShowTournaments(object sender, RoutedEventArgs e) => ShowPage(TournamentPage);
    private void ShowArchive(object sender, RoutedEventArgs e) => ShowPage(ArchivePage);

    private void ShowPage(UIElement page)
    {
        DashboardPage.Visibility = page == DashboardPage ? Visibility.Visible : Visibility.Collapsed;
        TournamentPage.Visibility = page == TournamentPage ? Visibility.Visible : Visibility.Collapsed;
        ArchivePage.Visibility = page == ArchivePage ? Visibility.Visible : Visibility.Collapsed;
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

    private async void OpenTournament(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 1 && e.AddedItems[0] is TournamentSummary selected)
            await model.OpenTournamentAsync(selected.Id);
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
