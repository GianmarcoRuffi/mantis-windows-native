using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using Mantis.Core;
using Microsoft.Data.Sqlite;

namespace Mantis.Desktop;

public partial class TournamentWindow : Window
{
    private readonly string archive;
    private readonly string id;
    private readonly SwissTournaments tournaments;
    private TournamentSummary summary;
    private TournamentDetails details;

    internal TournamentWindow(string archive, TournamentSummary tournament)
    {
        this.archive = archive;
        id = tournament.Id;
        tournaments = new SwissTournaments(archive);
        summary = tournament;
        details = tournaments.Details(id);
        InitializeComponent();
        Refresh();
    }

    private void Refresh()
    {
        summary = tournaments.Open(id).Tournament;
        details = tournaments.Details(id);
        Title = summary.Name;
        Header.Text = $"{summary.Name} · Turno {summary.CurrentRound}/{summary.RoundCount}";
        Metadata.Text = string.Join(" · ", new[] { summary.IsSwiss ? "Swiss" : "Eliminazione singola",
            details.Draft.Date.ToString("dd/MM/yyyy"), summary.Progress == "ACTIVE" ? "Aperto" : "Chiuso",
            details.Draft.Location, details.Draft.Organizer }.Where(value => !string.IsNullOrWhiteSpace(value)));
        Roster.ItemsSource = details.Enrollments;
        Playoffs.ItemsSource = details.Playoffs;
    }

    private void Run(Action operation, string message = "")
    {
        try
        {
            operation();
            Refresh();
            Feedback.Text = message;
        }
        catch (Exception e) when (IsOperationError(e))
        {
            Feedback.Text = e.Message;
        }
    }

    internal static bool IsOperationError(Exception e) => e is IOException or InvalidOperationException or
        InvalidDataException or UnauthorizedAccessException or SqliteException or JsonException or CryptographicException or HttpRequestException;

    private bool Confirm(string message) => MessageBox.Show(this, message, summary.Name,
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void EditMetadata(object sender, RoutedEventArgs e)
    {
        var draft = details.Draft;
        var dialog = new EditorDialog(this, "Dati evento", new EditorField("location", "Sede", draft.Location),
            new EditorField("organizer", "Organizzatore", draft.Organizer), new EditorField("referees", "Arbitri", draft.Referees, Multiline: true));
        if (dialog.ShowDialog() == true)
            Run(() => tournaments.SetMetadata(id, dialog.Value("location"), dialog.Value("organizer"), dialog.Value("referees")), "Dati evento salvati.");
    }

    private void Advance(object sender, RoutedEventArgs e)
    {
        PairingPlan? plan = null;
        Run(() => plan = tournaments.Advance(id, summary.CurrentRound), "Abbinamenti salvati.");
        if (plan?.RequiresRepair == true)
            Feedback.Text = "Il turno contiene incontri ripetuti. Apri gli abbinamenti manuali per correggerli.";
    }

    private void Manual(object sender, RoutedEventArgs e) => Run(() =>
    {
        var state = tournaments.OpenManualPairing(id);
        if (state.Matches.Count == 0)
            throw new InvalidOperationException("Abbina prima il turno.");
        var window = new ManualPairingWindow(this, state);
        if (window.ShowDialog() == true)
            tournaments.SaveManualPairing(id, state.Token, window.Draft);
    });

    private void Enroll(object sender, RoutedEventArgs e) => Run(() =>
    {
        var window = new PlayersWindow(archive, choose: true) { Owner = this };
        if (window.ShowDialog() == true && window.Selection is { } player)
            tournaments.Enroll(id, player.Id);
    });

    private TournamentEnrollment SelectedEnrollment() => Roster.SelectedItem as TournamentEnrollment ??
        throw new InvalidOperationException("Seleziona un iscritto.");

    private void RemoveEnrollment(object sender, RoutedEventArgs e) => Run(() =>
    {
        var player = SelectedEnrollment();
        if (Confirm($"Rimuovere l’iscrizione di {player.Name}?"))
            tournaments.RemoveEnrollment(id, player.Id);
    });

    private void ToggleDropped(object sender, RoutedEventArgs e) => Run(() =>
    {
        var player = SelectedEnrollment();
        if (Confirm(player.Dropped ? $"Riammettere {player.Name}?" : $"Ritirare {player.Name}?"))
            tournaments.SetDropped(id, player.Id, !player.Dropped);
    });

    private void CloseTournament(object sender, RoutedEventArgs e)
    {
        if (Confirm("Chiudere il torneo?"))
            Run(() => tournaments.Close(id), "Torneo chiuso.");
    }

    private void ReopenTournament(object sender, RoutedEventArgs e) => Run(() => tournaments.Reopen(id), "Torneo riaperto.");
    private void UndoAction(object sender, RoutedEventArgs e)
    {
        if (Confirm("Ripristinare la situazione precedente all’ultima azione?"))
            Run(() => tournaments.UndoAction(id, details.Checkpoint ?? throw new InvalidOperationException("Nessuna azione da annullare.")));
    }

    private void UndoRound(object sender, RoutedEventArgs e)
    {
        if (Confirm($"Annullare il turno {summary.CurrentRound}?"))
            Run(() => tournaments.UndoRound(id, summary.CurrentRound, details.Checkpoint));
    }

    private void RecoverRound(object sender, RoutedEventArgs e) => Run(() =>
        tournaments.RecoverRound(id, details.RecoveryId ?? throw new InvalidOperationException("Nessun turno in attesa di recupero.")));

    private void FinalizeSwiss(object sender, RoutedEventArgs e) => Run(() => tournaments.FinalizeSwiss(id));
    private void GenerateTop8(object sender, RoutedEventArgs e) => Run(() => tournaments.GenerateTop8(id));
    private void CancelTop8(object sender, RoutedEventArgs e)
    {
        if (Confirm("Rimuovere il tabellone Top 8 e i suoi risultati?"))
            Run(() => tournaments.CancelTop8(id));
    }

    private void AdvancePlayoff(object sender, RoutedEventArgs e) => Run(() =>
        tournaments.AdvancePlayoffs(id, details.Playoffs.Select(match => match.Stage).DefaultIfEmpty().Max()));

    private PlayoffTable SelectedPlayoff() => Playoffs.SelectedItem as PlayoffTable ??
        throw new InvalidOperationException("Seleziona un incontro playoff.");

    private void FirstPlayoffWinner(object sender, RoutedEventArgs e) => SavePlayoff(first: true);
    private void SecondPlayoffWinner(object sender, RoutedEventArgs e) => SavePlayoff(first: false);
    private void SavePlayoff(bool first) => Run(() =>
    {
        var match = SelectedPlayoff();
        bool later = details.Playoffs.Any(row => row.Stage > match.Stage);
        string name = first ? match.Player1 : match.Player2;
        if (Confirm($"Registrare la vittoria di {name}?" + (later ? " Le fasi successive verranno rimosse." : "")))
            tournaments.RecordPlayoffWinner(id, match.Id, match.WinnerId, first ? match.Player1Id : match.Player2Id, later);
    });

    private void PrintRoster(object sender, RoutedEventArgs e) => Run(() => ReportFiles.Save(this, "Iscritti", summary.Name,
        ["Cognome", "Nome", "UDE ID", "Stato"], details.Enrollments.OrderBy(p => p.LastName).ThenBy(p => p.FirstName)
            .Select<TournamentEnrollment, IReadOnlyList<string>>(p => [p.LastName, p.FirstName, p.UdeId ?? "", p.Dropped ? "Ritirato" : "Attivo"])));

    private void PrintPlayoff(object sender, RoutedEventArgs e) => Run(() =>
    {
        var selected = SelectedPlayoff();
        ReportFiles.Save(this, selected.StageLabel, summary.Name, ["Tavolo", "Giocatore 1", "Giocatore 2", "Vincitore"],
            details.Playoffs.Where(p => p.Stage == selected.Stage)
                .Select<PlayoffTable, IReadOnlyList<string>>(p => [p.Table.ToString(), p.Player1, p.Player2, p.Winner ?? ""]));
    });

    private async void Publish(object sender, RoutedEventArgs e)
    {
        try
        {
            if (summary.Progress != "FINISHED" || details.Draft.GameId != 1)
                throw new InvalidOperationException("Chiudi prima il torneo Yu-Gi-Oh!.");
            int? revision = details.RatingConflict;
            if (revision.HasValue && !Confirm($"Pubblicare i risultati sulla revisione online {revision} (locale {details.RatingRevision})?"))
                return;
            string? token = ProfileToken.Get();
            if (token is null)
            {
                var secret = new EditorDialog(this, "Token classifica", new EditorField("token", "Token Bearer", Secret: true));
                if (secret.ShowDialog() != true)
                    return;
                token = ProfileToken.Save(secret.Value("token"));
            }
            string tier = details.Draft.RatingTier;
            DateOnly date = details.Draft.Date;
            if (!details.RatingPending)
            {
                var dateField = new EditorField("date", "Data di gioco (AAAA-MM-GG)", date.ToString("yyyy-MM-dd"));
                var dialog = string.IsNullOrWhiteSpace(details.DeclaredRatingTier)
                    ? new EditorDialog(this, "Pubblica risultati", new EditorField("tier", "Categoria", tier, RatingClient.Tiers.ToArray()), dateField)
                    : new EditorDialog(this, $"Pubblica risultati · {tier}", dateField);
                if (dialog.ShowDialog() != true)
                    return;
                if (string.IsNullOrWhiteSpace(details.DeclaredRatingTier))
                    tier = dialog.Value("tier");
                date = dialog.Date("date");
            }
            IsEnabled = false;
            Feedback.Text = "Invio alla classifica…";
            var result = await Task.Run(() => RatingRemote.Client.PublishAsync(archive, id, token, date, tier, revision));
            Refresh();
            Feedback.Text = result.Message;
            if (result.Status == "token")
            {
                IsEnabled = true;
                var secret = new EditorDialog(this, "Aggiorna token classifica", new EditorField("token", "Nuovo token Bearer", Secret: true));
                if (secret.ShowDialog() == true)
                {
                    ProfileToken.Save(secret.Value("token"));
                    Feedback.Text = "Token aggiornato. Seleziona Pubblica risultati per riprovare.";
                }
            }
        }
        catch (Exception error) when (IsOperationError(error))
        {
            Feedback.Text = error.Message;
        }
        finally
        {
            IsEnabled = true;
        }
    }
}
