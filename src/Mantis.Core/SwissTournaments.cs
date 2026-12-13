using Microsoft.Data.Sqlite;

namespace Mantis.Core;

public sealed record TournamentSummary(string Id, string Name, string Progress, int CurrentRound, int RoundCount,
    string Type, string Format, string RoundCountMode, bool SwissFinalized)
{
    public bool IsSwiss => Type == "SWISS";
    public string TypeLabel => $"{Type} - {Format}";
    public string RoundLabel => $"{CurrentRound} / {RoundCount}";
}

public sealed record SwissMatch(string Id, int RoundNumber, int? TableNumber, string? Player1Id, string? Player2Id,
    string? Player1, string? Player2, string Result, int GamesWon1, int GamesWon2, bool IsBye)
{
    public bool CanRecordResult => Result == "PENDING" && Player1Id is not null && Player2Id is not null && !IsBye;
}

public sealed record Standing(string PlayerId, string Player, int Rank, int MatchPoints,
    int Tiebreaker1, int Tiebreaker2, int Tiebreaker3, int GamesLost);

public sealed record SwissRound(TournamentSummary Tournament, IReadOnlyList<SwissMatch> Matches,
    IReadOnlyList<Standing> Standings, int StandingsRound, bool RoundFinalized, bool CanRecordResults);

public sealed partial class SwissTournaments(string archivePath)
{
    public IReadOnlyList<TournamentSummary> List()
    {
        using var db = Archive.Open(archivePath, SqliteOpenMode.ReadOnly);
        return db.Read("""
            SELECT id, name, progress, currentRound, roundCount, type, format, roundCountMode, swissFinalized FROM Tournament
            ORDER BY CASE typeof(date) WHEN 'integer' THEN date ELSE unixepoch(date) * 1000 END DESC, id
            """, ReadSummary);
    }

    public SwissRound Open(string tournamentId, int? viewRound = null)
    {
        using var db = Archive.Open(archivePath, SqliteOpenMode.ReadOnly);
        using var tx = db.BeginTransaction(deferred: true);
        return Load(db, tx, tournamentId, viewRound);
    }

    public SwissRound RecordResult(string tournamentId, int expectedRound, string matchId, string winnerId,
        string expectedResult = "PENDING", bool historical = false) => Write((db, tx) =>
    {
        var tournament = GetTournament(db, tx, tournamentId);
        CheckActive(tournament);
        CheckNoPlayoffs(db, tx, tournamentId);
        var match = ReadMatches(db, tx, tournamentId, tournament.CurrentRound).SingleOrDefault(m => m.Id == matchId);
        var stored = StoredRounds(db, tx, tournamentId);
        if (tournament.CurrentRound != expectedRound || match is null || match.Result != expectedResult ||
            match.Player1Id is null || match.Player2Id is null || match.IsBye || match.RoundNumber <= 0 ||
            (!tournament.IsSwiss && match.RoundNumber < expectedRound) ||
            (!historical && (match.RoundNumber < expectedRound || stored.Contains(match.RoundNumber))))
            throw new InvalidOperationException("L’incontro non è più modificabile. Riapri il torneo.");

        bool clear = winnerId.Length == 0;
        if (clear && (match.RoundNumber != expectedRound || stored.Contains(expectedRound)))
            throw new InvalidOperationException("Il risultato di un turno concluso richiede un vincitore.");
        if (!clear && winnerId != match.Player1Id && winnerId != match.Player2Id)
            throw new ArgumentException("Il vincitore deve essere uno dei due giocatori.", nameof(winnerId));

        SwissCheckpoint.Write(db, tx, tournamentId, expectedRound);
        int wins1 = winnerId == match.Player1Id ? 1 : 0;
        int wins2 = winnerId == match.Player2Id ? 1 : 0;
        db.Execute("""
            UPDATE Match SET result = $result, gamesWon1 = $wins1, gamesWon2 = $wins2 WHERE id = $match;
            UPDATE Tournament SET swissFinalized = 0, updatedAt = $now WHERE id = $id;
            DELETE FROM TournamentSnapshot
                WHERE tournamentId = $id AND reason = 'BEFORE_ROUND_START' AND roundNumber > $round;
            """, tx, ("$result", clear ? "PENDING" : wins1 == 1 ? "P1_WIN" : "P2_WIN"), ("$wins1", wins1), ("$wins2", wins2),
            ("$match", matchId), ("$id", tournamentId), ("$round", match.RoundNumber), ("$now", Now));

        RebuildStoredStandings(db, tx, tournamentId, match.RoundNumber);
        var updated = Load(db, tx, tournamentId);
        if (!updated.RoundFinalized && updated.StandingsRound == expectedRound && updated.Standings.Count != 0)
        {
            WriteStandings(db, tx, tournamentId, expectedRound, updated.Standings);
            updated = updated with { RoundFinalized = true, CanRecordResults = false };
        }
        return updated;
    });

    private static TournamentSummary ReadSummary(SqliteDataReader row) =>
        new(row.GetString(0), row.GetString(1), row.GetString(2), row.GetInt32(3), row.GetInt32(4),
            row.GetString(5), row.GetString(6), row.GetString(7), row.GetBoolean(8));

    private static SwissRound Load(SqliteConnection db, SqliteTransaction tx, string tournamentId, int? viewRound = null)
    {
        var tournament = GetTournament(db, tx, tournamentId);
        var players = ReadEnrollments(db, tx, tournamentId).Select(e => (e.Id, e.Name)).ToArray();
        var matches = ReadMatches(db, tx, tournamentId, tournament.CurrentRound);

        var (finalized, playoffs) = db.Read("""
            SELECT EXISTS (SELECT 1 FROM Standing WHERE tournamentId = $id AND roundNumber = $round),
                EXISTS (SELECT 1 FROM PlayoffSeed WHERE tournamentId = $id)
            """, row => (row.GetBoolean(0), row.GetBoolean(1)), tx,
            ("$id", tournamentId), ("$round", tournament.CurrentRound)).Single();

        int selected = Math.Clamp(viewRound ?? tournament.CurrentRound, 0, tournament.CurrentRound);
        int standingsRound = matches.Where(m => m.RoundNumber <= selected).GroupBy(m => m.RoundNumber)
            .Where(round => round.All(m => m.Result != "PENDING"))
            .Select(round => round.Key).DefaultIfEmpty().Max();
        IReadOnlyList<Standing> standings = standingsRound > 0
            ? ReadStandings(db, tx, tournamentId, standingsRound)
            : [];
        if (standingsRound > 0 && (standings.Count == 0 || standings.Count != players.Length))
            standings = SwissStandings.Calculate(players, matches.Where(m => m.RoundNumber <= standingsRound));

        return new(tournament, matches.Where(m => m.RoundNumber == selected).ToArray(),
            standings, standingsRound, finalized, tournament.Progress == "ACTIVE" && selected == tournament.CurrentRound && !finalized && !playoffs);
    }

    private static List<Standing> ReadStandings(SqliteConnection db, SqliteTransaction tx, string id, int round) =>
        db.Read("""
            SELECT s.playerId, p.lastName || ' ' || p.firstName,
                row_number() OVER (ORDER BY s.rank NULLS LAST, s.id),
                s.matchPoints, s.tiebreaker1, s.tiebreaker2, s.tiebreaker3, s.gamesLost
            FROM Standing s JOIN Player p ON p.id = s.playerId
            WHERE s.tournamentId = $id AND s.roundNumber = $round ORDER BY s.rank NULLS LAST, s.id
            """, row => new Standing(row.GetString(0), row.GetString(1), row.GetInt32(2), row.GetInt32(3),
                row.GetInt32(4), row.GetInt32(5), row.GetInt32(6), row.GetInt32(7)), tx, ("$id", id), ("$round", round));

    private static TournamentSummary GetTournament(SqliteConnection db, SqliteTransaction tx, string tournamentId) =>
        db.Read("""
            SELECT id, name, progress, currentRound, roundCount, type, format, roundCountMode, swissFinalized
            FROM Tournament WHERE id = $id
            """, ReadSummary, tx, ("$id", tournamentId)).SingleOrDefault()
                ?? throw new InvalidOperationException("Torneo non trovato.");

    private static List<SwissMatch> ReadMatches(SqliteConnection db, SqliteTransaction tx, string tournamentId, int through) =>
        db.Read("""
            SELECT m.id, m.roundNumber, m.tableNumber, m.player1Id, m.player2Id,
                p1.lastName || ' ' || p1.firstName, p2.lastName || ' ' || p2.firstName,
                m.result, m.gamesWon1, m.gamesWon2, m.isBye
            FROM Match m LEFT JOIN Player p1 ON m.player1Id = p1.id LEFT JOIN Player p2 ON m.player2Id = p2.id
            WHERE m.tournamentId = $id AND m.roundNumber <= $round
            ORDER BY m.roundNumber, m.tableNumber, m.id
            """, row => new SwissMatch(row.GetString(0), row.GetInt32(1), row.IsDBNull(2) ? null : row.GetInt32(2),
                OptionalText(row, 3), OptionalText(row, 4), OptionalText(row, 5), OptionalText(row, 6),
                row.GetString(7), row.GetInt32(8), row.GetInt32(9), row.GetBoolean(10)),
            tx, ("$id", tournamentId), ("$round", through));

    private static string? OptionalText(SqliteDataReader row, int ordinal) =>
        row.IsDBNull(ordinal) ? null : row.GetString(ordinal);
}
