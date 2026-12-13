using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using Mantis.Core;
using Microsoft.Data.Sqlite;

namespace Mantis.Desktop;

public sealed record MatchRow(SwissMatch Match)
{
    public string Table => Match.IsBye ? "BYE" : Match.TableNumber?.ToString() ?? "—";
    public string? Player1 => Match.Player1;
    public string? Player2 => Match.Player2;
    public string Player1Result => Match.Result == "P1_WIN" ? "Vincitore" : "";
    public string Player2Result => Match.Result == "P2_WIN" ? "Vincitore" : "";
    public string Result => Match.Result == "PENDING" ? "Da registrare" : $"{Match.GamesWon1}–{Match.GamesWon2}";
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private const int TournamentPageSize = 25;
    private string? archivePath;
    private SwissRound? round;
    private MatchRow? selectedMatch;
    private IReadOnlyList<TournamentSummary> tournaments = [];
    private IReadOnlyList<MatchRow> matches = [];
    private IReadOnlyList<TournamentEnrollment> enrollments = [];
    private int tournamentPage = 1;
    private bool ready = true;
    private int playerCount;
    private string status = "Importa una copia SQLite di Mantis per aprire un torneo.";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string ProfileDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), RatingRemote.ProfileName, "Archivi");

    private string SelectionFile => Path.Combine(ProfileDirectory, "archivio-attivo.txt");
    public bool Ready => ready;
    public string? ActiveArchive => archivePath;
    public SwissRound? Current => round;
    public bool HasTournament => round is not null;
    public bool HasArchive => archivePath is not null;
    public string Status => status;
    public string ArchiveLabel => archivePath is null ? "Nessun archivio aperto" : Path.GetFileName(archivePath);
    public IReadOnlyList<TournamentSummary> Tournaments => tournaments;
    public IReadOnlyList<TournamentSummary> TournamentPageItems =>
        tournaments.Skip((tournamentPage - 1) * TournamentPageSize).Take(TournamentPageSize).ToArray();
    public string TournamentPaginationRangeLabel => tournaments.Count == 0
        ? "0 risultati"
        : $"{(tournamentPage - 1) * TournamentPageSize + 1}–{Math.Min(tournamentPage * TournamentPageSize, tournaments.Count)} di {tournaments.Count}";
    public string TournamentPageLabel => $"Pagina {tournamentPage} di {TournamentPageCount}";
    public bool CanGoToPreviousTournamentPage => tournamentPage > 1;
    public bool CanGoToNextTournamentPage => tournamentPage < TournamentPageCount;
    public string PlayerCountLabel => HasArchive ? playerCount.ToString() : "—";
    public string TournamentCountLabel => HasArchive ? tournaments.Count.ToString() : "—";
    public IReadOnlyList<MatchRow> Matches => matches;
    public IReadOnlyList<Standing> Standings => round?.Standings ?? [];
    public string RoundLabel => round is null ? "Seleziona un torneo" :
        $"{round.Tournament.Name} · Turno {RequestedRound ?? round.Tournament.CurrentRound}/{round.Tournament.RoundCount}";
    public string StandingsLabel => round?.StandingsRound > 0
        ? $"Classifica dopo il turno {round.StandingsRound}" : "Classifica";

    public MatchRow? SelectedMatch
    {
        get => selectedMatch;
        set
        {
            selectedMatch = value;
            Notify();
            Notify(nameof(CanRecord));
            Notify(nameof(CanCorrect));
            NotifyPlayerControls();
        }
    }

    public bool CanCorrect => round?.Tournament.Progress == "ACTIVE" && SelectedMatch?.Match is
        { IsBye: false, Player1Id: not null, Player2Id: not null, Result: not "PENDING" };
    public bool CanRecord => round?.CanRecordResults == true && SelectedMatch?.Match.CanRecordResult == true;

    public bool Player1Dropped => IsDropped(SelectedMatch?.Match.Player1Id);
    public bool Player2Dropped => IsDropped(SelectedMatch?.Match.Player2Id);
    public bool CanDropPlayer1 => CanDrop(SelectedMatch?.Match.Player1Id);
    public bool CanDropPlayer2 => CanDrop(SelectedMatch?.Match.Player2Id);

    private bool IsDropped(string? id) => enrollments.Any(p => p.Id == id && p.Dropped);
    private bool CanDrop(string? id) => id is not null && round?.Tournament.Progress == "ACTIVE" &&
        (RequestedRound is null || RequestedRound == round.Tournament.CurrentRound);
    private void NotifyPlayerControls()
    {
        Notify(nameof(Player1Dropped));
        Notify(nameof(Player2Dropped));
        Notify(nameof(CanDropPlayer1));
        Notify(nameof(CanDropPlayer2));
    }

    public async Task ToggleDropAsync(bool first)
    {
        await RunAsync(async () =>
        {
            var before = round ?? throw new InvalidOperationException("Seleziona un torneo.");
            string? playerId = first ? SelectedMatch?.Match.Player1Id : SelectedMatch?.Match.Player2Id;
            if (!CanDrop(playerId) || playerId is null)
                throw new InvalidOperationException("Il giocatore selezionato non è modificabile.");
            bool dropped = !IsDropped(playerId);
            var service = GetService();
            await Task.Run(() => service.SetDropped(before.Tournament.Id, playerId, dropped));
            enrollments = await Task.Run(() => service.Details(before.Tournament.Id).Enrollments);
            SetRound(await Task.Run(() => service.Open(before.Tournament.Id, RequestedRound)));
            SetStatus(dropped ? "Giocatore ritirato." : "Giocatore riammesso.");
        });
        NotifyPlayerControls();
    }

    public Task LoadProfileAsync() => RunAsync(async () =>
    {
        if (!File.Exists(SelectionFile))
            return;
        string name = (await File.ReadAllTextAsync(SelectionFile)).Trim();
        if (name != Path.GetFileName(name))
            throw new InvalidDataException("La selezione salvata non identifica una copia del profilo.");
        await SelectArchiveAsync(Path.Combine(ProfileDirectory, name));
    });

    public Task ImportAsync(string source) => RunAsync(async () =>
    {
        string filename = $"{Path.GetFileNameWithoutExtension(source)}-{Guid.NewGuid():N}.db";
        string destination = Path.Combine(ProfileDirectory, filename);
        await Task.Run(() => Archive.Import(source, destination));
        await SelectArchiveAsync(destination);
        SetStatus("Copia verificata e aperta.");
    });

    public Task OpenArchiveAsync(string path) => RunAsync(() => SelectArchiveAsync(path));

    public Task RefreshPlayerCountAsync() => RunAsync(async () =>
    {
        string path = archivePath ?? throw new InvalidOperationException("Apri prima un archivio.");
        playerCount = await Task.Run(() => new Players(path).List().Count);
        Notify(nameof(PlayerCountLabel));
    });

    public Task ExportAsync(string destination) => RunAsync(async () =>
    {
        string source = archivePath ?? throw new InvalidOperationException("Apri prima un archivio.");
        await Task.Run(() => Archive.Export(source, destination));
        SetStatus($"Backup verificato salvato in {destination}");
    });

    public Task OpenTournamentAsync(string id, int? viewRound = null) => RunAsync(async () =>
    {
        var service = GetService();
        SetRound(null);
        RequestedRound = viewRound;
        enrollments = await Task.Run(() => service.Details(id).Enrollments);
        SetRound(await Task.Run(() => service.Open(id, viewRound)));
        SetStatus(round!.Tournament.Progress == "FINISHED" ? "Torneo chiuso." : "");
    });

    private int? RequestedRound { get; set; }
    public Task RecordWinnerAsync(bool first, bool historical = false) => RunAsync(async () =>
    {
        var before = round ?? throw new InvalidOperationException("Seleziona un torneo.");
        var match = SelectedMatch?.Match ?? throw new InvalidOperationException("Seleziona un incontro.");
        string? winner = first ? match.Player1Id : match.Player2Id;
        if (!(historical ? CanCorrect : CanRecord) || winner is null)
            throw new InvalidOperationException("L’incontro selezionato non è modificabile.");
        var service = GetService();
        var updated = await Task.Run(() =>
            service.RecordResult(before.Tournament.Id, before.Tournament.CurrentRound, match.Id, winner, match.Result, historical));
        if (RequestedRound is { } requested && requested != updated.Tournament.CurrentRound)
            updated = await Task.Run(() => service.Open(before.Tournament.Id, requested));
        SetRound(updated);
        SetStatus(updated.RoundFinalized ? "Risultato registrato e turno confermato." : "Risultato registrato.");
    });

    public Task ReloadArchiveAsync() => OpenArchiveAsync(archivePath ??
        throw new InvalidOperationException("Apri prima un archivio."));

    public void MoveTournamentPage(int offset)
    {
        int next = Math.Clamp(tournamentPage + offset, 1, TournamentPageCount);
        if (next == tournamentPage)
            return;
        tournamentPage = next;
        NotifyTournamentPagination();
    }

    public Task DeleteTournamentAsync(string id) => RunAsync(async () =>
    {
        var service = GetService();
        await Task.Run(() => service.Delete(id));
        tournaments = await Task.Run(service.List);
        tournamentPage = Math.Min(tournamentPage, TournamentPageCount);
        if (round?.Tournament.Id == id)
        {
            RequestedRound = null;
            enrollments = [];
            SetRound(null);
        }
        Notify(nameof(Tournaments));
        Notify(nameof(TournamentCountLabel));
        NotifyTournamentPagination();
        SetStatus("Torneo eliminato correttamente.");
    });

    public Task NewArchiveAsync() => RunAsync(async () =>
    {
        string filename = $"mantis-{Guid.NewGuid():N}.db";
        string destination = Path.Combine(ProfileDirectory, filename);
        await Task.Run(() => Archive.Create(destination));
        await SelectArchiveAsync(destination);
    });

    private async Task SelectArchiveAsync(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), ProfileDirectory,
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Per aprire un archivio esterno usa Importa copia.");
        var entries = await Task.Run(() =>
        {
            Archive.Verify(path);
            return (Tournaments: new SwissTournaments(path).List(), PlayerCount: new Players(path).List().Count);
        });
        string temporary = SelectionFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, Path.GetFileName(path));
            File.Move(temporary, SelectionFile, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }

        archivePath = path;
        tournaments = entries.Tournaments;
        tournamentPage = 1;
        playerCount = entries.PlayerCount;
        SetRound(null);
        Notify(nameof(HasArchive));
        Notify(nameof(ArchiveLabel));
        Notify(nameof(Tournaments));
        Notify(nameof(PlayerCountLabel));
        Notify(nameof(TournamentCountLabel));
        NotifyTournamentPagination();
        SetStatus(tournaments.Count == 0 ? "L’archivio non contiene tornei." : "Archivio verificato.");
    }

    private int TournamentPageCount => Math.Max(1, (int)Math.Ceiling(tournaments.Count / (double)TournamentPageSize));

    private void NotifyTournamentPagination()
    {
        Notify(nameof(TournamentPageItems));
        Notify(nameof(TournamentPaginationRangeLabel));
        Notify(nameof(TournamentPageLabel));
        Notify(nameof(CanGoToPreviousTournamentPage));
        Notify(nameof(CanGoToNextTournamentPage));
    }

    private SwissTournaments GetService() =>
        new(archivePath ?? throw new InvalidOperationException("Apri prima un archivio."));

    private async Task RunAsync(Func<Task> action)
    {
        if (!ready)
            return;
        ready = false;
        Notify(nameof(Ready));
        try
        {
            await action();
        }
        catch (SqliteException e) when (e.SqliteErrorCode is 5 or 6)
        {
            SetStatus("Archivio occupato. Chiudi le altre operazioni e riprova.");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
            or SqliteException or InvalidOperationException or ArgumentException)
        {
            SetStatus(e.Message);
        }
        finally
        {
            ready = true;
            Notify(nameof(Ready));
        }
    }

    private void SetRound(SwissRound? value)
    {
        string? selectedId = selectedMatch?.Match.Id;
        round = value;
        matches = value?.Matches.Select(m => new MatchRow(m)).ToArray() ?? [];
        SelectedMatch = matches.FirstOrDefault(m => m.Match.Id == selectedId);
        Notify(nameof(Matches));
        Notify(nameof(Current));
        Notify(nameof(RoundLabel));
        Notify(nameof(StandingsLabel));
        Notify(nameof(Standings));
        Notify(nameof(HasTournament));
    }

    private void SetStatus(string value)
    {
        status = value;
        Notify(nameof(Status));
    }

    private void Notify([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
