namespace Mantis.Core;

public sealed record ManualPairingDraft(string Player1Id, string? Player2Id, int? TableNumber, bool IsBye, string? Id = null);

public sealed record ManualPairingState(IReadOnlyList<SwissMatch> Matches, string Token);

public static class ManualPairing
{
    public static bool IsValid(IReadOnlyList<ManualPairingDraft> draft, IReadOnlyList<SwissMatch> original)
    {
        if (draft.Count == 0 || draft.Any(m => string.IsNullOrEmpty(m.Player1Id) ||
            m.Player2Id == "" || m.TableNumber <= 0 || (m.IsBye && m.Player2Id is not null)))
            return false;
        var ids = draft.Where(m => m.Id is not null).Select(m => m.Id!).ToArray();
        var numbers = draft.Where(m => m.TableNumber.HasValue).Select(m => m.TableNumber!.Value).ToArray();
        var expected = original.SelectMany(m => new[] { m.Player1Id, m.Player2Id })
            .OfType<string>().Order(StringComparer.Ordinal).ToArray();
        var actual = draft.SelectMany(m => new[] { m.Player1Id, m.Player2Id })
            .OfType<string>().Order(StringComparer.Ordinal).ToArray();
        if (!expected.SequenceEqual(actual) || actual.Distinct(StringComparer.Ordinal).Count() != actual.Length ||
            ids.Distinct(StringComparer.Ordinal).Count() != ids.Length || numbers.Distinct().Count() != numbers.Length)
            return false;
        return draft.All(m => m.Id is null || original.Any(originalMatch => originalMatch.Id == m.Id
            && originalMatch.Player1Id == m.Player1Id && originalMatch.Player2Id == m.Player2Id
            && originalMatch.IsBye == m.IsBye && originalMatch.TableNumber == m.TableNumber));
    }
}

public sealed partial class SwissTournaments
{
    public ManualPairingState OpenManualPairing(string id)
    {
        using var db = Archive.Open(archivePath, Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly);
        using var tx = db.BeginTransaction(deferred: true);
        var t = GetTournament(db, tx, id);
        return new(ReadMatches(db, tx, id, t.CurrentRound).Where(m => m.RoundNumber == t.CurrentRound).ToArray(),
            SwissCheckpoint.Fingerprint(SwissCheckpoint.Capture(db, tx, id)));
    }

    public void SaveManualPairing(string id, string expectedToken, IReadOnlyList<ManualPairingDraft> draft) =>
        Write((db, tx) =>
        {
            var t = GetTournament(db, tx, id);
            CheckActive(t);
            CheckNoPlayoffs(db, tx, id);
            if (t.CurrentRound == 0 || StoredRounds(db, tx, id).Contains(t.CurrentRound) ||
                SwissCheckpoint.Fingerprint(SwissCheckpoint.Capture(db, tx, id)) != expectedToken)
                throw new InvalidOperationException("Gli abbinamenti sono cambiati. Riapri il turno.");
            var matches = ReadMatches(db, tx, id, t.CurrentRound).Where(m => m.RoundNumber == t.CurrentRound).ToArray();
            if (!ManualPairing.IsValid(draft, matches))
                throw new InvalidDataException("Ogni giocatore deve comparire una volta e ogni tavolo deve essere univoco.");
            var placeholders = matches.Where(m => m.Player1Id is not null && m.Player2Id is null &&
                !m.IsBye && m.Result == "PENDING").Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
            var preserved = draft.Where(d => d.Id is not null && !placeholders.Contains(d.Id))
                .Select(d => d.Id!).ToHashSet(StringComparer.Ordinal);
            var removed = matches.Where(m => !preserved.Contains(m.Id)).ToArray();
            if (removed.Length == 0)
                return false;
            SwissCheckpoint.Write(db, tx, id, t.CurrentRound, "BEFORE_MANUAL_PAIRING_CHANGE");
            foreach (var match in removed)
                db.Execute("DELETE FROM Match WHERE id = $match AND tournamentId = $id",
                    tx, ("$match", match.Id), ("$id", id));

            var used = draft.Select(m => m.TableNumber).OfType<int>().ToHashSet();
            foreach (var row in draft.Where(m => m.Id is null || !preserved.Contains(m.Id)))
            {
                int table = row.TableNumber ?? NextFree(used);
                used.Add(table);
                InsertMatch(db, tx, id, t.CurrentRound, table, new Pairing(row.Player1Id, row.Player2Id), manual: true);
            }
            return true;
        });

    private static int NextFree(HashSet<int> used)
    {
        int next = 1;
        while (used.Contains(next))
            next++;
        return next;
    }
}
