using Microsoft.Data.Sqlite;

namespace Mantis.Core;

public sealed record TournamentDraft(string Name, DateOnly Date, string Type = "SWISS", string Format = "CONSTRUCTED",
    int GameId = 1, int RoundCount = 4, bool AutomaticRounds = false, string RatingTier = "Local",
    string? Location = null, string? Organizer = null, string? Referees = null);

public sealed record TournamentEnrollment(string Id, string FirstName, string LastName, string? UdeId, bool Dropped, int? DroppedRound)
{
    public string Name => $"{LastName} {FirstName}";
}

public sealed record PlayoffTable(string Id, int Stage, int Table, string Player1Id, string Player2Id,
    string Player1, string Player2, string? WinnerId)
{
    public string StageLabel => Stage switch { 1 => "Quarti", 2 => "Semifinali", _ => "Finale" };
    public string? Winner => WinnerId == Player1Id ? Player1 : WinnerId == Player2Id ? Player2 : null;
}

public sealed record TournamentDetails(TournamentDraft Draft, IReadOnlyList<TournamentEnrollment> Enrollments,
    IReadOnlyList<PlayoffTable> Playoffs, IReadOnlyList<int> Rounds, string? Checkpoint, string? RecoveryId,
    int RatingRevision, int? RatingConflict, bool RatingPending, string? DeclaredRatingTier);

public sealed partial class SwissTournaments
{
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public TournamentSummary Create(TournamentDraft input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Type is not ("SWISS" or "SINGLE_ELIM") ||
            input.Format is not ("CONSTRUCTED" or "SEALED" or "DRAFT") ||
            input.GameId is not (1 or 2) || input.RoundCount <= 0)
            throw new InvalidDataException("Inserisci nome e configurazione del torneo.");
        string id = Guid.NewGuid().ToString("N");
        return Write((db, tx) =>
        {
            db.Execute("""
                INSERT INTO Tournament (id, name, date, type, format, gameId, roundCount, roundCountMode,
                    ratingTier, location, organizer, referees, updatedAt)
                VALUES ($id, $name, $date, $type, $format, $game, $rounds, $mode, $tier, $location, $organizer, $referees, $now)
                """, tx, ("$id", id), ("$name", input.Name.Trim()), ("$date", ArchiveDates.Write(input.Date)),
                ("$type", input.Type), ("$format", input.Format), ("$game", input.GameId), ("$rounds", input.RoundCount),
                ("$mode", input.AutomaticRounds || input.Type == "SINGLE_ELIM" ? "AUTO" : "MANUAL"),
                ("$tier", Players.Clean(input.RatingTier) ?? "Local"), ("$location", Metadata(input.Location, 120)),
                ("$organizer", Metadata(input.Organizer, 160)), ("$referees", Referees(input.Referees)), ("$now", Now));
            return GetTournament(db, tx, id);
        });
    }

    public void Delete(string id) => Write((db, tx) =>
    {
        _ = GetTournament(db, tx, id);
        bool protectedRating = db.Read("""
            SELECT ratingRevision > 0 OR ratingPending IS NOT NULL
            FROM Tournament WHERE id = $id
            """, row => row.GetBoolean(0), tx, ("$id", id)).Single();
        if (protectedRating)
            throw new InvalidOperationException("Torneo pubblicato, eliminazione bloccata.");

        db.Execute("""
            DELETE FROM TournamentSnapshot WHERE tournamentId = $id;
            DELETE FROM Standing WHERE tournamentId = $id;
            DELETE FROM Match WHERE tournamentId = $id;
            DELETE FROM Enrollment WHERE tournamentId = $id;
            DELETE FROM Tournament WHERE id = $id;
            """, tx, ("$id", id));
        return true;
    });

    public TournamentDetails Details(string tournamentId)
    {
        using var db = Archive.Open(archivePath, SqliteOpenMode.ReadOnly);
        using var tx = db.BeginTransaction(deferred: true);
        var metadata = db.Read("""
            SELECT date, type, format, gameId, roundCount, roundCountMode, ratingTier, name, location,
                organizer, referees, ratingRevision, ratingConflict, ratingPending IS NOT NULL
            FROM Tournament WHERE id = $id
            """, row => (Draft: new TournamentDraft(row.GetString(7), ArchiveDates.Read(row, 0)
                ?? throw new InvalidDataException("Data del torneo non valida."), row.GetString(1), row.GetString(2),
                row.GetInt32(3), row.GetInt32(4), row.GetString(5) == "AUTO", OptionalText(row, 6) ?? "Local",
                OptionalText(row, 8), OptionalText(row, 9), OptionalText(row, 10)), Revision: row.GetInt32(11),
                Conflict: row.IsDBNull(12) ? (int?)null : row.GetInt32(12), Pending: row.GetBoolean(13), Tier: OptionalText(row, 6)),
            tx, ("$id", tournamentId)).Single();
        var rounds = db.Read("SELECT DISTINCT roundNumber FROM Match WHERE tournamentId = $id ORDER BY roundNumber DESC",
            row => row.GetInt32(0), tx, ("$id", tournamentId));
        string? checkpoint = LatestCheckpoint(db, tx, tournamentId)?.Id;
        string? recovery = db.Read("SELECT id FROM TournamentRoundRecovery WHERE tournamentId = $id",
            row => row.GetString(0), tx, ("$id", tournamentId)).SingleOrDefault();
        return new(metadata.Draft, ReadEnrollments(db, tx, tournamentId), ReadPlayoffs(db, tx, tournamentId),
            rounds, checkpoint, recovery, metadata.Revision, metadata.Conflict, metadata.Pending, metadata.Tier);
    }

    public void SetMetadata(string id, string? location, string? organizer, string? referees) =>
        Write((db, tx) => db.Execute("""
            UPDATE Tournament SET location = $location, organizer = $organizer, referees = $referees, updatedAt = $now
            WHERE id = $id
            """, tx, ("$id", id), ("$location", Metadata(location, 120)), ("$organizer", Metadata(organizer, 160)),
            ("$referees", Referees(referees)), ("$now", Now)));

    public void Enroll(string id, string playerId) => Write((db, tx) =>
    {
        var tournament = GetTournament(db, tx, id);
        var round = Load(db, tx, id);
        var playoffs = ReadPlayoffs(db, tx, id);
        CheckActive(tournament);
        if (tournament.CurrentRound > 0 && (!tournament.IsSwiss || tournament.SwissFinalized ||
            !round.RoundFinalized || tournament.CurrentRound >= tournament.RoundCount || playoffs.Count > 0 ||
            db.Read("SELECT 1 FROM Match WHERE tournamentId = $id AND roundNumber = $next LIMIT 1",
                row => row.GetInt32(0), tx, ("$id", id), ("$next", tournament.CurrentRound + 1)).Count != 0))
            throw new InvalidOperationException("Iscrizioni chiuse per questo turno.");

        if (ReadEnrollments(db, tx, id).Any(p => p.Id == playerId))
            throw new InvalidOperationException("Giocatore già iscritto.");
        return db.Execute("""
            INSERT INTO Enrollment (id, playerId, tournamentId) VALUES ($key, $player, $id);
            DELETE FROM TournamentRoundRecovery WHERE tournamentId = $id;
            """, tx, ("$key", Key()), ("$player", playerId), ("$id", id));
    });

    public void RemoveEnrollment(string id, string playerId) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckActive(t);
        if (t.CurrentRound != 0)
            throw new InvalidOperationException("Dopo il primo turno usa il ritiro.");
        return db.Execute("""
            DELETE FROM Enrollment WHERE tournamentId = $id AND playerId = $player;
            DELETE FROM TournamentRoundRecovery WHERE tournamentId = $id;
            """, tx, ("$id", id), ("$player", playerId));
    });

    public void SetDropped(string id, string playerId, bool dropped) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckActive(t);
        CheckNoPlayoffs(db, tx, id);
        var entry = ReadEnrollments(db, tx, id).SingleOrDefault(p => p.Id == playerId);
        if (entry is null || entry.Dropped == dropped)
            throw new InvalidOperationException("Lo stato dell’iscritto è già cambiato.");
        SwissCheckpoint.Write(db, tx, id, t.CurrentRound, dropped ? "BEFORE_DROP_PLAYER" : "BEFORE_RESTORE_PLAYER");
        db.Execute("""
            UPDATE Enrollment SET dropped = $dropped, droppedRound = $round
            WHERE tournamentId = $id AND playerId = $player
            """, tx, ("$id", id), ("$player", playerId), ("$dropped", dropped),
            ("$round", dropped ? t.CurrentRound : null));
        if (dropped)
            return true;

        var playedRounds = ReadMatches(db, tx, id, t.CurrentRound)
            .Where(m => m.Player1Id == playerId || m.Player2Id == playerId)
            .Select(m => m.RoundNumber).ToHashSet();
        for (int round = (entry.DroppedRound ?? 0) + 1; round <= t.CurrentRound; round++)
        {
            if (playedRounds.Contains(round))
                continue;
            db.Execute("""
                INSERT INTO Match (id, tournamentId, roundNumber, player1Id, result, gamesWon2, isManual)
                VALUES ($key, $id, $round, $player, 'P2_WIN', 1, 1)
                """, tx, ("$key", Key()), ("$id", id), ("$round", round), ("$player", playerId));
        }
        RebuildStoredStandings(db, tx, id, 0);
        return true;
    });

    public PairingPlan Advance(string id, int expectedRound, Func<double>? draw = null) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckActive(t);
        CheckNoPlayoffs(db, tx, id);
        if (t.CurrentRound != expectedRound || t.SwissFinalized || (t.IsSwiss && t.CurrentRound >= t.RoundCount))
            throw new InvalidOperationException("Il torneo non può avanzare.");
        var enrollments = ReadEnrollments(db, tx, id);
        var active = enrollments.Where(p => !p.Dropped).ToArray();
        if (active.Length == 0)
            throw new InvalidOperationException("Iscrivi almeno un giocatore attivo.");
        var matches = ReadMatches(db, tx, id, t.CurrentRound);
        FinalizeRound(db, tx, t, enrollments, matches);

        int next = t.CurrentRound + 1;
        int rounds = t.RoundCount;
        PairingPlan plan;
        if (t.IsSwiss)
        {
            var points = SwissStandings.Calculate(enrollments.Select(e => (e.Id, e.Name)), matches)
                .ToDictionary(s => s.PlayerId);
            var history = Histories(matches);
            plan = PairingRules.Swiss(enrollments.Select(e => new PairingPlayer(e.Id, points[e.Id].MatchPoints,
                history.GetValueOrDefault(e.Id) ?? [], e.FirstName, e.LastName, e.Dropped)).ToArray(), draw);
            if (t.CurrentRound == 0 && t.RoundCountMode == "AUTO")
                rounds = PairingRules.AutomaticRounds(active.Length);
            if (rounds != t.RoundCount)
                db.Execute("UPDATE Tournament SET roundCount = $count WHERE id = $id",
                    tx, ("$id", id), ("$count", rounds));
        }
        else
        {
            var entrants = PairingRules.EliminationEntrants(t.CurrentRound, active.Select(p => p.Id), matches);
            if (entrants.Length < 2)
                throw new InvalidOperationException("L’eliminazione non ha altri incontri.");
            rounds = t.CurrentRound + PairingRules.EliminationRounds(entrants.Length);
            plan = new(PairingRules.Elimination(entrants, next == 1, draw), "elimination", false);
        }

        SwissCheckpoint.Write(db, tx, id, next, "BEFORE_ROUND_START");
        for (int i = 0; i < plan.Tables.Count; i++)
            InsertMatch(db, tx, id, next, i + 1, plan.Tables[i], manual: false);
        db.Execute("UPDATE Tournament SET currentRound = $next, roundCount = $count, updatedAt = $now WHERE id = $id",
            tx, ("$id", id), ("$next", next), ("$count", rounds), ("$now", Now));
        return plan;
    });

    public void Close(string id) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckActive(t);
        var playoffs = ReadPlayoffs(db, tx, id);
        if (playoffs.Count > 0 && !playoffs.Any(m => m.Stage == 3 && m.WinnerId is not null))
            throw new InvalidOperationException("Completa la finale del playoff.");
        SwissCheckpoint.Write(db, tx, id, t.CurrentRound == 0 ? null : t.CurrentRound, "BEFORE_CLOSE_TOURNAMENT");
        FinalizeRound(db, tx, t, ReadEnrollments(db, tx, id), ReadMatches(db, tx, id, t.CurrentRound));
        return ChangeProgress(db, tx, id, "FINISHED");
    });

    public void Reopen(string id) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckNoPendingRating(db, tx, id);
        if (t.Progress != "FINISHED")
            throw new InvalidOperationException("Il torneo non risulta chiuso.");
        SwissCheckpoint.Write(db, tx, id, t.CurrentRound, "BEFORE_REOPEN_TOURNAMENT");
        return ChangeProgress(db, tx, id, "ACTIVE");
    });

    public void UndoAction(string id, string expectedCheckpoint) => Write((db, tx) =>
    {
        CheckNoPendingRating(db, tx, id);
        var checkpoint = LatestCheckpoint(db, tx, id);
        if (checkpoint is null || checkpoint.Id != expectedCheckpoint)
            throw new InvalidOperationException("Il checkpoint è cambiato.");
        if (ReadPlayoffs(db, tx, id).Count != 0 && checkpoint.Reason is not
            ("BEFORE_PLAYOFF_RESULT" or "BEFORE_PLAYOFF_ADVANCE" or "BEFORE_CLOSE_TOURNAMENT" or "BEFORE_REOPEN_TOURNAMENT"))
            throw new InvalidOperationException("Annulla prima il tabellone playoff.");
        RestoreAndDiscard(db, tx, id, checkpoint);
        return true;
    });

    public void UndoRound(string id, int expectedRound, string? expectedCheckpoint) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckNoPendingRating(db, tx, id);
        CheckNoPlayoffs(db, tx, id);
        if (t.CurrentRound != expectedRound || expectedRound <= 0 || LatestCheckpoint(db, tx, id)?.Id != expectedCheckpoint)
            throw new InvalidOperationException("Il turno è cambiato.");
        string before = SwissCheckpoint.Capture(db, tx, id);
        var start = db.Read("""
            SELECT id, sequence, reason, data FROM TournamentSnapshot WHERE tournamentId = $id AND
                reason = 'BEFORE_ROUND_START' AND roundNumber = $round ORDER BY sequence DESC LIMIT 1
            """, ReadCheckpoint, tx, ("$id", id), ("$round", expectedRound)).SingleOrDefault();
        if (start is not null)
        {
            RestoreAndDiscard(db, tx, id, start);
        }
        else
        {
            db.Execute("""
                DELETE FROM Match WHERE tournamentId = $id AND roundNumber >= $round;
                DELETE FROM Standing WHERE tournamentId = $id AND roundNumber >= $round;
                DELETE FROM TournamentSnapshot WHERE tournamentId = $id AND roundNumber >= $round;
                UPDATE Tournament SET currentRound = $round - 1, progress = 'ACTIVE', swissFinalized = 0,
                    updatedAt = $now WHERE id = $id
                """, tx, ("$id", id), ("$round", expectedRound), ("$now", Now));
        }
        string baseline = SwissCheckpoint.Fingerprint(SwissCheckpoint.Capture(db, tx, id));
        return db.Execute("""
            INSERT INTO TournamentRoundRecovery (id, tournamentId, roundNumber, data, baseline)
            VALUES ($key, $id, $round, $data, $baseline)
            ON CONFLICT(tournamentId) DO UPDATE SET id = excluded.id, roundNumber = excluded.roundNumber,
                data = excluded.data, baseline = excluded.baseline
            """, tx, ("$id", id), ("$key", Key()), ("$round", expectedRound), ("$data", before), ("$baseline", baseline));
    });

    public void RecoverRound(string id, string expectedRecovery) => Write((db, tx) =>
    {
        CheckNoPendingRating(db, tx, id);
        CheckNoPlayoffs(db, tx, id);
        var recovery = db.Read("""
            SELECT roundNumber, data, baseline FROM TournamentRoundRecovery
            WHERE tournamentId = $id AND id = $recovery
            """, row => (Round: row.GetInt32(0), Payload: row.GetString(1), Baseline: row.GetString(2)),
            tx, ("$id", id), ("$recovery", expectedRecovery)).SingleOrDefault();
        if (recovery.Round == 0 || recovery.Baseline != SwissCheckpoint.Fingerprint(SwissCheckpoint.Capture(db, tx, id)))
            throw new InvalidOperationException("I dati del torneo sono cambiati dopo l’annullamento.");
        SwissCheckpoint.Write(db, tx, id, recovery.Round, "BEFORE_ROUND_START");
        SwissCheckpoint.Restore(db, tx, id, recovery.Payload);
        return true;
    });

    private T Write<T>(Func<SqliteConnection, SqliteTransaction, T> action)
    {
        using var db = Archive.Open(archivePath);
        using var tx = db.BeginTransaction(deferred: false);
        T result = action(db, tx);
        tx.Commit();
        return result;
    }

    private static List<TournamentEnrollment> ReadEnrollments(SqliteConnection db, SqliteTransaction tx, string id) =>
        db.Read("""
            SELECT p.id, p.firstName, p.lastName, p.udeId, e.dropped, e.droppedRound
            FROM Enrollment e JOIN Player p ON p.id = e.playerId WHERE e.tournamentId = $id
            ORDER BY e.rowid
            """, row => new TournamentEnrollment(row.GetString(0), row.GetString(1), row.GetString(2),
                OptionalText(row, 3), row.GetBoolean(4), row.IsDBNull(5) ? null : row.GetInt32(5)), tx, ("$id", id));

    private static List<PlayoffTable> ReadPlayoffs(SqliteConnection db, SqliteTransaction tx, string id) => db.Read("""
        SELECT m.id, m.stage, m.tableNumber, m.player1Id, m.player2Id,
            coalesce(p1.lastName || ' ' || p1.firstName, m.player1Id),
            coalesce(p2.lastName || ' ' || p2.firstName, m.player2Id), m.winnerId
        FROM PlayoffMatch m LEFT JOIN Player p1 ON m.player1Id = p1.id LEFT JOIN Player p2 ON m.player2Id = p2.id
        WHERE m.tournamentId = $id ORDER BY m.stage, m.tableNumber
        """, row => new PlayoffTable(row.GetString(0), row.GetInt32(1), row.GetInt32(2), row.GetString(3),
            row.GetString(4), row.GetString(5), row.GetString(6), OptionalText(row, 7)), tx, ("$id", id));

    private static void CheckActive(TournamentSummary t)
    {
        if (t.Progress != "ACTIVE")
            throw new InvalidOperationException("Il torneo è chiuso.");
    }

    private static void CheckNoPlayoffs(SqliteConnection db, SqliteTransaction tx, string id)
    {
        if (db.Read("SELECT 1 FROM PlayoffSeed WHERE tournamentId = $id LIMIT 1",
            row => row.GetInt32(0), tx, ("$id", id)).Count != 0)
            throw new InvalidOperationException("Il tabellone playoff è già stato creato.");
    }

    private static void CheckNoPendingRating(SqliteConnection db, SqliteTransaction tx, string id)
    {
        if (db.Read("SELECT 1 FROM Tournament WHERE id = $id AND ratingPending IS NOT NULL",
            row => row.GetInt32(0), tx, ("$id", id)).Count != 0)
            throw new InvalidOperationException("Completa l’invio rating pendente.");
    }

    private static void FinalizeRound(SqliteConnection db, SqliteTransaction tx, TournamentSummary t,
        IReadOnlyList<TournamentEnrollment> players, IReadOnlyList<SwissMatch> matches)
    {
        if (t.CurrentRound == 0)
            return;
        var current = matches.Where(m => m.RoundNumber == t.CurrentRound).ToArray();
        if (current.Length == 0 || current.Any(m => m.Result == "PENDING"))
            throw new InvalidOperationException("Completa tutti gli incontri del turno.");
        if (StoredRounds(db, tx, t.Id).Contains(t.CurrentRound))
            return;
        var standings = SwissStandings.Calculate(players.Select(p => (p.Id, p.Name)), matches);
        WriteStandings(db, tx, t.Id, t.CurrentRound, standings);
    }

    private static int[] StoredRounds(SqliteConnection db, SqliteTransaction tx, string id) =>
        db.Read("SELECT DISTINCT roundNumber FROM Standing WHERE tournamentId = $id ORDER BY roundNumber",
            row => row.GetInt32(0), tx, ("$id", id)).ToArray();

    private static void WriteStandings(SqliteConnection db, SqliteTransaction tx, string id, int round,
        IReadOnlyList<Standing> standings)
    {
        foreach (var standing in standings)
            db.Execute("""
                INSERT INTO Standing (id, playerId, tournamentId, roundNumber, matchPoints, tiebreaker1,
                    tiebreaker2, tiebreaker3, gamesWon, gamesLost, gamesDrawn, rank)
                VALUES ($key, $player, $tournament, $round, $points, $t1, $t2, $t3, $points, $lost, 0, $rank)
                """, tx, ("$key", Key()), ("$player", standing.PlayerId), ("$tournament", id), ("$round", round),
                ("$points", standing.MatchPoints), ("$t1", standing.Tiebreaker1), ("$t2", standing.Tiebreaker2),
                ("$t3", standing.Tiebreaker3), ("$lost", standing.GamesLost), ("$rank", standing.Rank));
    }

    private static void RebuildStoredStandings(SqliteConnection db, SqliteTransaction tx, string id, int fromRound)
    {
        var rounds = StoredRounds(db, tx, id).Where(round => round >= fromRound).ToArray();
        if (rounds.Length == 0)
            return;
        var players = ReadEnrollments(db, tx, id).Select(p => (p.Id, p.Name)).ToArray();
        var matches = ReadMatches(db, tx, id, rounds[^1]);
        db.Execute("DELETE FROM Standing WHERE tournamentId = $id AND roundNumber >= $round",
            tx, ("$id", id), ("$round", fromRound));
        foreach (int round in rounds)
            WriteStandings(db, tx, id, round,
                SwissStandings.Calculate(players, matches.Where(m => m.RoundNumber <= round)));
    }

    internal static void RebuildLegacyStandings(SqliteConnection db, SqliteTransaction tx, string id)
    {
        var players = ReadEnrollments(db, tx, id).Select(p => (p.Id, p.Name)).ToArray();
        var matches = ReadMatches(db, tx, id, int.MaxValue);
        foreach (int round in StoredRounds(db, tx, id))
            foreach (var s in SwissStandings.Calculate(players, matches.Where(m => m.RoundNumber <= round)))
                db.Execute("""
                    UPDATE Standing SET matchPoints = $points, tiebreaker1 = $t1, tiebreaker2 = $t2,
                        tiebreaker3 = $t3, gamesWon = $points, gamesLost = $lost, gamesDrawn = 0, rank = $rank
                    WHERE tournamentId = $id AND roundNumber = $round AND playerId = $player
                    """, tx, ("$id", id), ("$round", round), ("$player", s.PlayerId), ("$points", s.MatchPoints),
                    ("$t1", s.Tiebreaker1), ("$t2", s.Tiebreaker2), ("$t3", s.Tiebreaker3), ("$lost", s.GamesLost), ("$rank", s.Rank));
    }

    private static Dictionary<string, List<string>> Histories(IEnumerable<SwissMatch> matches)
    {
        var history = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var match in matches.Where(m => m.Result != "PENDING"))
        {
            Add(match.Player1Id, match.IsBye ? "BYE" : match.Player2Id);
            Add(match.Player2Id, match.Player1Id);
        }
        return history;

        void Add(string? player, string? opponent)
        {
            if (player is null || opponent is null)
                return;
            if (!history.TryGetValue(player, out var opponents))
                history.Add(player, opponents = []);
            opponents.Add(opponent);
        }
    }

    private static void InsertMatch(SqliteConnection db, SqliteTransaction tx, string id, int round, int table,
        Pairing pairing, bool manual) => db.Execute("""
        INSERT INTO Match (id, tournamentId, roundNumber, tableNumber, player1Id, player2Id, result,
            gamesWon1, gamesWon2, isBye, isManual)
        VALUES ($key, $id, $round, $table, $first, $second, $result, $wins, 0, $bye, $manual)
        """, tx, ("$key", Key()), ("$id", id), ("$round", round), ("$table", table), ("$first", pairing.Player1Id),
        ("$second", pairing.Player2Id), ("$result", pairing.IsBye ? "P1_WIN" : "PENDING"),
        ("$wins", pairing.IsBye ? 1 : 0), ("$bye", pairing.IsBye), ("$manual", manual));

    private sealed record Checkpoint(string Id, int Sequence, string Reason, string Payload);

    private static Checkpoint ReadCheckpoint(SqliteDataReader row) =>
        new(row.GetString(0), row.GetInt32(1), row.GetString(2), row.GetString(3));

    private static Checkpoint? LatestCheckpoint(SqliteConnection db, SqliteTransaction tx, string id) => db.Read("""
        SELECT id, sequence, reason, data FROM TournamentSnapshot
        WHERE tournamentId = $id ORDER BY sequence DESC LIMIT 1
        """, ReadCheckpoint, tx, ("$id", id)).SingleOrDefault();

    private static void RestoreAndDiscard(SqliteConnection db, SqliteTransaction tx, string id, Checkpoint checkpoint)
    {
        SwissCheckpoint.Restore(db, tx, id, checkpoint.Payload);
        db.Execute("""
            DELETE FROM TournamentSnapshot WHERE tournamentId = $id AND sequence >= $sequence;
            DELETE FROM TournamentRoundRecovery WHERE tournamentId = $id;
            """, tx, ("$id", id), ("$sequence", checkpoint.Sequence));
    }

    private static int ChangeProgress(SqliteConnection db, SqliteTransaction tx, string id, string progress) =>
        db.Execute("UPDATE Tournament SET progress = $state, updatedAt = $now WHERE id = $id",
            tx, ("$id", id), ("$state", progress), ("$now", Now));

    private static string? Metadata(string? value, int limit)
    {
        if (value?.Length > limit)
            throw new InvalidDataException($"Il campo accetta al massimo {limit} caratteri.");
        return Players.Clean(value);
    }

    private static string? Referees(string? value) => Metadata(value, 2000) is { } names
        ? string.Join("\n", names.Split('\n').Select(name => name.Trim()).Where(name => name.Length > 0))
        : null;

    private static string Key() => Guid.NewGuid().ToString("N");
}
