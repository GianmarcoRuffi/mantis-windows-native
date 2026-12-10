using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Mantis.Core;

internal static class SwissCheckpoint
{
    internal static string Write(SqliteConnection db, SqliteTransaction tx, string tournamentId, int? round,
        string reason = "BEFORE_UPDATE_MATCH_RESULT")
    {
        string payload = Capture(db, tx, tournamentId);
        string key = Guid.NewGuid().ToString("N");
        db.Execute("""
            INSERT INTO TournamentSnapshot (id, tournamentId, reason, roundNumber, data)
            VALUES ($checkpoint, $id, $reason, $round, $data);
            DELETE FROM TournamentRoundRecovery WHERE tournamentId = $id;
            """, tx, ("$checkpoint", key), ("$id", tournamentId), ("$reason", reason),
            ("$round", round), ("$data", payload));
        return key;
    }

    internal static string Fingerprint(string payload) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

    internal static string Capture(SqliteConnection db, SqliteTransaction tx, string tournamentId)
    {
        // Field names, field order and array order follow captureTournament in Mantis 2.0.6.
        return db.Read("""
            SELECT json_object(
                'version', 1,
                'tournament', json_object('currentRound', currentRound, 'progress', progress,
                    'swissFinalized', json(CASE swissFinalized WHEN 0 THEN 'false' ELSE 'true' END),
                    'roundCountMode', roundCountMode, 'roundCount', roundCount),
                'playoffSeeds', (
                    SELECT json_group_array(json_object('id', id, 'tournamentId', tournamentId,
                        'playerId', playerId, 'seed', seed))
                    FROM (SELECT * FROM PlayoffSeed WHERE tournamentId = $id ORDER BY id)
                ),
                'playoffMatches', (
                    SELECT json_group_array(json_object('id', id, 'tournamentId', tournamentId,
                        'stage', stage, 'tableNumber', tableNumber, 'player1Id', player1Id,
                        'player2Id', player2Id, 'winnerId', winnerId))
                    FROM (SELECT * FROM PlayoffMatch WHERE tournamentId = $id ORDER BY id)
                ),
                'enrollments', (
                    SELECT json_group_array(json_object('id', id, 'playerId', playerId,
                        'tournamentId', tournamentId,
                        'dropped', json(CASE dropped WHEN 0 THEN 'false' ELSE 'true' END),
                        'droppedRound', droppedRound))
                    FROM (SELECT * FROM Enrollment WHERE tournamentId = $id ORDER BY id)
                ),
                'matches', (
                    SELECT json_group_array(json_object('id', id, 'tournamentId', tournamentId,
                        'roundNumber', roundNumber, 'tableNumber', tableNumber, 'player1Id', player1Id,
                        'player2Id', player2Id, 'result', result, 'gamesWon1', gamesWon1, 'gamesWon2', gamesWon2,
                        'isBye', json(CASE isBye WHEN 0 THEN 'false' ELSE 'true' END),
                        'isManual', json(CASE isManual WHEN 0 THEN 'false' ELSE 'true' END)))
                    FROM (SELECT * FROM Match WHERE tournamentId = $id ORDER BY roundNumber, tableNumber, id)
                ),
                'standings', (
                    SELECT json_group_array(json_object('id', id, 'playerId', playerId,
                        'tournamentId', tournamentId, 'roundNumber', roundNumber, 'matchPoints', matchPoints,
                        'tiebreaker1', tiebreaker1, 'tiebreaker2', tiebreaker2, 'tiebreaker3', tiebreaker3,
                        'gamesWon', gamesWon, 'gamesLost', gamesLost, 'gamesDrawn', gamesDrawn, 'rank', rank))
                    FROM (SELECT * FROM Standing WHERE tournamentId = $id ORDER BY roundNumber, rank, id)
                )
            ) FROM Tournament WHERE id = $id
            """, row => row.GetString(0), tx, ("$id", tournamentId)).Single();
    }

    internal static void Restore(SqliteConnection db, SqliteTransaction tx, string tournamentId, string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Checkpoint torneo non valido.");
        foreach (var array in new[] { "enrollments", "matches", "standings" })
            if (!root.TryGetProperty(array, out var value) || value.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Checkpoint torneo incompleto.");
        bool legacy = !root.TryGetProperty("version", out var version);
        if (!legacy)
        {
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number is not (0 or 1))
                throw new InvalidDataException("Versione del checkpoint non supportata.");
            legacy = number == 0;
        }

        db.Execute("""
            DELETE FROM PlayoffMatch WHERE tournamentId = $id;
            DELETE FROM PlayoffSeed WHERE tournamentId = $id;
            DELETE FROM Standing WHERE tournamentId = $id;
            DELETE FROM Match WHERE tournamentId = $id;
            DELETE FROM Enrollment WHERE tournamentId = $id;
            UPDATE Tournament SET
                currentRound = $json ->> '$.tournament.currentRound',
                progress = $json ->> '$.tournament.progress',
                swissFinalized = coalesce($json ->> '$.tournament.swissFinalized', 0),
                roundCount = coalesce($json ->> '$.tournament.roundCount', roundCount),
                roundCountMode = coalesce($json ->> '$.tournament.roundCountMode', roundCountMode),
                updatedAt = $now WHERE id = $id;

            INSERT INTO PlayoffSeed (id, tournamentId, playerId, seed)
            SELECT value ->> '$.id', $id, value ->> '$.playerId', value ->> '$.seed'
            FROM json_each($json, '$.playoffSeeds');
            INSERT INTO PlayoffMatch (id, tournamentId, stage, tableNumber, player1Id, player2Id, winnerId)
            SELECT item.value ->> '$.id', $id, item.value ->> '$.stage',
                CASE WHEN $legacy AND (item.value ->> '$.stage') = 1 AND s1.seed + s2.seed = 9 THEN
                    CASE min(s1.seed, s2.seed) WHEN 1 THEN 1 WHEN 4 THEN 2 WHEN 2 THEN 3 WHEN 3 THEN 4
                        ELSE item.value ->> '$.tableNumber' END
                    ELSE item.value ->> '$.tableNumber' END,
                item.value ->> '$.player1Id', item.value ->> '$.player2Id', item.value ->> '$.winnerId'
            FROM json_each($json, '$.playoffMatches') item
                LEFT JOIN PlayoffSeed s1 ON s1.tournamentId = $id AND s1.playerId = (item.value ->> '$.player1Id')
                LEFT JOIN PlayoffSeed s2 ON s2.tournamentId = $id AND s2.playerId = (item.value ->> '$.player2Id');
            INSERT INTO Enrollment (id, playerId, tournamentId, dropped, droppedRound)
            SELECT value ->> '$.id', value ->> '$.playerId', $id, value ->> '$.dropped', value ->> '$.droppedRound'
            FROM json_each($json, '$.enrollments');
            INSERT INTO Match (id, tournamentId, roundNumber, tableNumber, player1Id, player2Id, result,
                gamesWon1, gamesWon2, isBye, isManual)
            SELECT value ->> '$.id', $id, value ->> '$.roundNumber', value ->> '$.tableNumber',
                value ->> '$.player1Id', value ->> '$.player2Id', value ->> '$.result',
                value ->> '$.gamesWon1', value ->> '$.gamesWon2', value ->> '$.isBye',
                coalesce(value ->> '$.isManual', 0)
            FROM json_each($json, '$.matches');
            INSERT INTO Standing (id, playerId, tournamentId, roundNumber, matchPoints, tiebreaker1,
                tiebreaker2, tiebreaker3, gamesWon, gamesLost, gamesDrawn, rank)
            SELECT value ->> '$.id', value ->> '$.playerId', $id, value ->> '$.roundNumber',
                value ->> '$.matchPoints', coalesce(value ->> '$.tiebreaker1', 0),
                coalesce(value ->> '$.tiebreaker2', 0), coalesce(value ->> '$.tiebreaker3', 0),
                value ->> '$.gamesWon', value ->> '$.gamesLost', value ->> '$.gamesDrawn', value ->> '$.rank'
            FROM json_each($json, '$.standings');
            """, tx, ("$id", tournamentId), ("$json", payload), ("$legacy", legacy),
            ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));

        if (!legacy)
            return;
        db.Execute("""
            UPDATE Match SET
                gamesWon1 = CASE WHEN result = 'PENDING' THEN 0 WHEN isBye OR result IN ('P1_WIN', 'BYE', 'DRAW') THEN 1
                    WHEN result = 'P2_WIN' THEN 0 ELSE gamesWon1 END,
                gamesWon2 = CASE WHEN result = 'PENDING' OR isBye OR result IN ('P1_WIN', 'BYE') THEN 0
                    WHEN result IN ('P2_WIN', 'DRAW') THEN 1 ELSE gamesWon2 END
            WHERE tournamentId = $id
            """, tx, ("$id", tournamentId));
        SwissTournaments.RebuildLegacyStandings(db, tx, tournamentId);
    }
}
