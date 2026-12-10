using Microsoft.Data.Sqlite;

namespace Mantis.Core;

public sealed partial class SwissTournaments
{
    public void FinalizeSwiss(string id) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckActive(t);
        CheckNoPlayoffs(db, tx, id);
        if (!t.IsSwiss || t.SwissFinalized || t.CurrentRound != t.RoundCount)
            throw new InvalidOperationException("Completa l’ultimo turno dello Swiss.");
        FinalizeRound(db, tx, t, ReadEnrollments(db, tx, id), ReadMatches(db, tx, id, t.CurrentRound));
        SwissCheckpoint.Write(db, tx, id, t.CurrentRound, "BEFORE_SWISS_FINAL");
        return SetSwissFinalized(db, tx, id, true);
    });

    public void GenerateTop8(string id) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckActive(t);
        CheckNoPlayoffs(db, tx, id);
        if (!t.IsSwiss || !t.SwissFinalized || t.RoundCount < 5)
            throw new InvalidOperationException("La Top 8 richiede uno Swiss completato di almeno cinque turni.");
        var enrollments = ReadEnrollments(db, tx, id);
        var active = enrollments.Where(p => !p.Dropped).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var seeds = SwissStandings.Calculate(enrollments.Select(p => (p.Id, p.Name)),
            ReadMatches(db, tx, id, t.CurrentRound)).Where(row => active.Contains(row.PlayerId)).Take(8).ToArray();
        if (seeds.Length != 8)
            throw new InvalidOperationException("Servono otto giocatori attivi per la Top 8.");
        SwissCheckpoint.Write(db, tx, id, t.CurrentRound, "BEFORE_TOP8");
        for (int i = 0; i < seeds.Length; i++)
            db.Execute("INSERT INTO PlayoffSeed (id, tournamentId, playerId, seed) VALUES ($key, $id, $player, $seed)",
                tx, ("$key", Key()), ("$id", id), ("$player", seeds[i].PlayerId), ("$seed", i + 1));
        InsertPlayoffs(db, tx, id, 1, PairingRules.QuarterfinalSeeds.Select(pair =>
            new Pairing(seeds[pair.First - 1].PlayerId, seeds[pair.Second - 1].PlayerId)));
        return true;
    });

    public void CancelTop8(string id) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckActive(t);
        if (ReadPlayoffs(db, tx, id).Count == 0)
            throw new InvalidOperationException("Nessuna Top 8 da annullare.");
        SwissCheckpoint.Write(db, tx, id, t.CurrentRound, "BEFORE_CANCEL_TOP8");
        db.Execute("""
            DELETE FROM PlayoffMatch WHERE tournamentId = $id;
            DELETE FROM PlayoffSeed WHERE tournamentId = $id;
            """, tx, ("$id", id));
        return SetSwissFinalized(db, tx, id, false);
    });

    public void RecordPlayoffWinner(string id, string matchId, string? expectedWinner, string winner, bool clearLater = false) =>
        Write((db, tx) =>
        {
            var t = GetTournament(db, tx, id);
            CheckActive(t);
            var tables = ReadPlayoffs(db, tx, id);
            var match = tables.SingleOrDefault(m => m.Id == matchId);
            if (match is null || match.WinnerId != expectedWinner || (winner != match.Player1Id && winner != match.Player2Id))
                throw new InvalidOperationException("L’incontro playoff è cambiato.");
            if (!clearLater && tables.Any(m => m.Stage > match.Stage))
                throw new InvalidOperationException("Per correggere l’incontro conferma la rimozione delle fasi successive.");
            SwissCheckpoint.Write(db, tx, id, t.CurrentRound, "BEFORE_PLAYOFF_RESULT");
            return db.Execute("""
                DELETE FROM PlayoffMatch WHERE tournamentId = $id AND stage > $stage;
                UPDATE PlayoffMatch SET winnerId = $winner WHERE id = $match AND tournamentId = $id
                """, tx, ("$id", id), ("$stage", match.Stage), ("$winner", winner), ("$match", matchId));
        });

    public void AdvancePlayoffs(string id, int stage) => Write((db, tx) =>
    {
        var t = GetTournament(db, tx, id);
        CheckActive(t);
        var all = ReadPlayoffs(db, tx, id);
        var current = all.Where(m => m.Stage == stage).ToArray();
        if (all.Any(m => m.Stage > stage) || current.Any(m => m.WinnerId is null))
            throw new InvalidOperationException("Completa la fase playoff corrente.");
        var pairings = PairingRules.NextPlayoff(current.Select(m => m.WinnerId!).ToArray(), stage);
        SwissCheckpoint.Write(db, tx, id, t.CurrentRound, "BEFORE_PLAYOFF_ADVANCE");
        InsertPlayoffs(db, tx, id, stage + 1, pairings);
        return true;
    });

    private static int SetSwissFinalized(SqliteConnection db, SqliteTransaction tx, string id, bool finalized) =>
        db.Execute("UPDATE Tournament SET swissFinalized = $final, updatedAt = $now WHERE id = $id",
            tx, ("$id", id), ("$final", finalized), ("$now", Now));

    private static void InsertPlayoffs(SqliteConnection db, SqliteTransaction tx, string id, int stage,
        IEnumerable<Pairing> pairings)
    {
        int table = 0;
        foreach (var pairing in pairings)
            db.Execute("""
                INSERT INTO PlayoffMatch (id, tournamentId, stage, tableNumber, player1Id, player2Id)
                VALUES ($key, $id, $stage, $table, $first, $second)
                """, tx, ("$key", Key()), ("$id", id), ("$stage", stage), ("$table", ++table),
                ("$first", pairing.Player1Id), ("$second", pairing.Player2Id));
    }
}
