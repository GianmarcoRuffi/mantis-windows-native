using System.IO;
using System.Windows;
using Mantis.Core;
using Microsoft.Win32;

namespace Mantis.Desktop;

public partial class MainWindow
{
    private async void NewArchive(object sender, RoutedEventArgs e) => await model.NewArchiveAsync();
    private void OpenTimer(object sender, RoutedEventArgs e) => new TimerWindow { Owner = this }.Show();
    private void OpenRating(object sender, RoutedEventArgs e) => new RatingWindow(RatingRemote.Client) { Owner = this }.Show();

    private async void OpenPlayers(object sender, RoutedEventArgs e) => await ShowPlayersAsync(false);
    private async void NewPlayer(object sender, RoutedEventArgs e) => await ShowPlayersAsync(true);

    private async Task ShowPlayersAsync(bool create)
    {
        try
        {
            new PlayersWindow(ActiveArchive, createOnOpen: create) { Owner = this }.ShowDialog();
            await model.RefreshPlayerCountAsync();
        }
        catch (Exception error) when (TournamentWindow.IsOperationError(error)) { ShowError(error); }
    }

    private string ActiveArchive => model.ActiveArchive ?? throw new InvalidOperationException("Apri prima un archivio.");
    private SwissRound ActiveTournament => model.Current ?? throw new InvalidOperationException("Seleziona un torneo.");

    private async void NewTournament(object sender, RoutedEventArgs e)
    {
        var dialog = new EditorDialog(this, "Nuovo torneo", new EditorField("name", "_Nome"),
            new EditorField("date", "_Data (AAAA-MM-GG)", DateTime.Today.ToString("yyyy-MM-dd")),
            new EditorField("type", "Tipo", "Swiss", ["Swiss", "Eliminazione singola"]),
            new EditorField("format", "Formato", "Costruito", ["Costruito", "Sealed", "Draft"]),
            new EditorField("game", "Gioco", "Yu-Gi-Oh!", ["Yu-Gi-Oh!", "VS System"]),
            new EditorField("mode", "Numero turni", "Automatico", ["Automatico", "Manuale"]),
            new EditorField("rounds", "Turni (modalità manuale)", "4"),
            new EditorField("tier", "Categoria rating", "Local", RatingClient.Tiers.ToArray()),
            new EditorField("location", "Sede"),
            new EditorField("organizer", "Organizzatore"), new EditorField("referees", "Arbitri", Multiline: true));
        if (dialog.ShowDialog() != true)
            return;
        try
        {
            var service = new SwissTournaments(ActiveArchive);
            var created = service.Create(new TournamentDraft(dialog.Value("name"), dialog.Date("date"),
                dialog.Value("type") == "Swiss" ? "SWISS" : "SINGLE_ELIM",
                dialog.Value("format") switch { "Sealed" => "SEALED", "Draft" => "DRAFT", _ => "CONSTRUCTED" },
                dialog.Value("game") == "Yu-Gi-Oh!" ? 1 : 2, dialog.Number("rounds", 1),
                dialog.Value("mode") == "Automatico", RatingTier: dialog.Value("tier"), Location: dialog.Value("location"),
                Organizer: dialog.Value("organizer"), Referees: dialog.Value("referees")));
            await model.ReloadArchiveAsync();
            ShowPage(TournamentPage);
            TournamentList.SelectedItem = model.Tournaments.SingleOrDefault(t => t.Id == created.Id);
        }
        catch (Exception error) when (TournamentWindow.IsOperationError(error))
        {
            ShowError(error);
        }
    }

    private async void ManageTournament(object sender, RoutedEventArgs e)
    {
        try
        {
            var tournament = ActiveTournament.Tournament;
            new TournamentWindow(ActiveArchive, tournament) { Owner = this }.ShowDialog();
            await model.OpenTournamentAsync(tournament.Id);
        }
        catch (Exception error) when (TournamentWindow.IsOperationError(error))
        {
            ShowError(error);
        }
    }

    private async void ViewRound(object sender, RoutedEventArgs e)
    {
        try
        {
            var t = ActiveTournament.Tournament;
            var numbers = new SwissTournaments(ActiveArchive).Details(t.Id).Rounds.Select(r => r.ToString()).ToArray();
            if (numbers.Length == 0)
                throw new InvalidOperationException("Questo torneo non ha turni.");
            var dialog = new EditorDialog(this, "Apri turno", new EditorField("round", "Turno", t.CurrentRound.ToString(), numbers));
            if (dialog.ShowDialog() == true)
                await model.OpenTournamentAsync(t.Id, dialog.Number("round", 1));
        }
        catch (Exception error) when (TournamentWindow.IsOperationError(error))
        {
            ShowError(error);
        }
    }

    private async void CorrectMatch(object sender, RoutedEventArgs e)
    {
        var match = model.SelectedMatch?.Match;
        if (!model.CanCorrect || match?.Player1 is null || match.Player2 is null)
            return;
        string first = $"1 · {match.Player1}";
        string second = $"2 · {match.Player2}";
        var dialog = new EditorDialog(this, "Correggi esito", new EditorField("winner", "Giocatore vincente",
            match.Result == "P1_WIN" ? first : second, [first, second]));
        if (dialog.ShowDialog() == true && MessageBox.Show(this, "Correggere il risultato e ricalcolare la classifica?",
            "Risultato", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.RecordWinnerAsync(dialog.Value("winner") == first, historical: true);
    }

    private void PrintMatches(object sender, RoutedEventArgs e) => RunWindow(() =>
    {
        var t = ActiveTournament;
        ReportFiles.Save(this, "Abbinamenti", t.Tournament.Name, ["Tavolo", "Giocatore 1", "Giocatore 2", "Risultato"],
            t.Matches.Select<SwissMatch, IReadOnlyList<string>>(match =>
            {
                var row = new MatchRow(match);
                return [row.Table, row.Player1 ?? "", row.Player2 ?? "", row.Result];
            }));
    });

    private void PrintStandings(object sender, RoutedEventArgs e) => RunWindow(() =>
    {
        var t = ActiveTournament;
        ReportFiles.Save(this, "Classifica", $"{t.Tournament.Name} · Turno {t.StandingsRound}",
            ["Pos.", "Giocatore", "Punti", "T1", "T2", "T3"],
            t.Standings.Select<Standing, IReadOnlyList<string>>(s => [s.Rank.ToString(), s.Player, s.MatchPoints.ToString(),
                s.Tiebreaker1.ToString(), s.Tiebreaker2.ToString(), s.Tiebreaker3.ToString()]));
    });

    private async void CatalogMenu(object sender, RoutedEventArgs e)
    {
        try
        {
            var action = new EditorDialog(this, "Catalogo storico",
                new EditorField("action", "Operazione", "Importa con anteprima", ["Importa con anteprima", "Esporta catalogo"]));
            if (action.ShowDialog() != true)
                return;
            var service = new Catalog(ActiveArchive);
            if (action.Value("action") == "Esporta catalogo")
            {
                var save = new SaveFileDialog { Filter = "Catalogo JSON|*.json", DefaultExt = ".json", FileName = "mantis-catalogo.json" };
                if (save.ShowDialog(this) == true)
                    await File.WriteAllTextAsync(save.FileName, CatalogFormat.Serialize(service.Export()));
                return;
            }
            var open = new OpenFileDialog { Filter = "Catalogo JSON|*.json" };
            if (open.ShowDialog(this) != true)
                return;
            if (new FileInfo(open.FileName).Length > CatalogFormat.MaximumFileBytes)
                throw new InvalidDataException("Il catalogo supera 5 MiB.");
            string json = await File.ReadAllTextAsync(open.FileName);
            var preview = service.Preview(json);
            string prompt = $"Giocatori da aggiungere: {preview.PlayersInserted} (già presenti: {preview.PlayersSkipped}).\n" +
                $"Tornei da aggiungere: {preview.TournamentsInserted} (già presenti: {preview.TournamentsSkipped}).\nImportare il catalogo?";
            if (MessageBox.Show(this, prompt, "Anteprima catalogo", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            var imported = service.Import(json);
            await model.ReloadArchiveAsync();
            MessageBox.Show(this, $"Importati {imported.PlayersInserted} giocatori e {imported.TournamentsInserted} tornei.", "Catalogo");
        }
        catch (Exception error) when (TournamentWindow.IsOperationError(error) || error is FormatException)
        {
            ShowError(error);
        }
    }

    private void RunWindow(Action action)
    {
        try { action(); }
        catch (Exception error) when (TournamentWindow.IsOperationError(error)) { ShowError(error); }
    }

    private void ShowError(Exception error) => MessageBox.Show(this, error.Message, "Mantis", MessageBoxButton.OK, MessageBoxImage.Warning);
}
