using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Mantis.Core;

public sealed record CatalogCounts(int PlayersInserted, int PlayersSkipped, int TournamentsInserted, int TournamentsSkipped);

public sealed partial class Catalog(string archivePath)
{
    public CatalogCounts Preview(string json) => Apply(json, preview: true);
    public CatalogCounts Import(string json) => Apply(json, preview: false);

    public CatalogV1 Export()
    {
        using var db = Archive.Open(archivePath, SqliteOpenMode.ReadOnly);
        using var tx = db.BeginTransaction(deferred: true);
        var players = db.Read("""
            SELECT firstName, lastName, coalesce(nullif(udeId, ''), legacyUdeId) AS publicUde
            FROM Player ORDER BY lastName, firstName, coalesce(publicUde, '')
            """, row => new CatalogPlayer(row.GetString(0), row.GetString(1), Text(row, 2)), tx);
        var tournaments = db.Read("""
            SELECT coalesce(legacySourceId, id) AS sourceId, name,
                CASE typeof(date) WHEN 'text' THEN date(date) ELSE date(date / 1000.0, 'unixepoch') END AS played,
                type, format, gameId, roundCount, nullif(location, '')
            FROM Tournament ORDER BY played, name, sourceId
            """, row => new CatalogTournament(row.GetString(0), row.GetString(1), row.GetString(2),
                row.GetString(3), row.GetString(4), row.GetInt32(5), row.GetInt64(6), Text(row, 7)), tx);
        return new(players.ToImmutableArray(), tournaments.ToImmutableArray());
    }

    private CatalogCounts Apply(string json, bool preview)
    {
        var input = CatalogFormat.Parse(json);
        if (input.Tournaments.Any(t => t.RoundCount > int.MaxValue))
            throw new InvalidDataException("Numero di turni oltre il limite dell’archivio.");
        using var db = Archive.Open(archivePath, preview ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite);
        using var tx = db.BeginTransaction(deferred: preview);
        var present = db.Read("SELECT firstName, lastName, udeId, legacyUdeId FROM Player",
            row => (First: row.GetString(0), Last: row.GetString(1), Ude: Text(row, 2), Legacy: Text(row, 3)), tx);
        var playerKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var player in present)
        {
            if (!string.IsNullOrEmpty(player.Legacy))
                playerKeys.Add(Identity(player.First, player.Last, player.Legacy));
            if (!string.IsNullOrEmpty(player.Ude))
                playerKeys.Add(Identity(player.First, player.Last, player.Ude));
            if ((string.IsNullOrEmpty(player.Ude) || TemporaryPattern().IsMatch(player.Ude) || Players.TemporaryUde(player.Ude)) &&
                string.IsNullOrEmpty(player.Legacy))
                playerKeys.Add(Identity(player.First, player.Last, null));
        }
        var tournamentKeys = db.Read("SELECT coalesce(legacySourceId, id) FROM Tournament",
            row => row.GetString(0), tx).ToHashSet(StringComparer.Ordinal);

        var players = input.Players.Where(p => playerKeys.Add(Identity(p.FirstName, p.LastName, p.UdeId))).ToArray();
        var tournaments = input.Tournaments.Where(t => tournamentKeys.Add(t.SourceId)).ToArray();
        var counts = new CatalogCounts(players.Length, input.Players.Length - players.Length,
            tournaments.Length, input.Tournaments.Length - tournaments.Length);

        if (preview)
            return counts;
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var reserved = players.Select(p => p.UdeId).OfType<string>().Where(Players.TemporaryUde).ToArray();
        foreach (var player in players)
        {
            string? ude = player.UdeId;
            bool temporary = ude is not null && (LegacyTemporary(ude) || TemporaryPattern().IsMatch(ude));
            db.Execute("""
                INSERT INTO Player (id, firstName, lastName, udeId, legacyUdeId, updatedAt)
                VALUES ($id, $first, $last, $official, $legacy, $now)
                """, tx, ("$id", Guid.NewGuid().ToString("N")), ("$first", player.FirstName), ("$last", player.LastName),
                ("$official", temporary || ude is null ? Players.NextTemporaryUde(db, tx, reserved) : ude),
                ("$legacy", temporary ? ude : null), ("$now", now));
        }
        foreach (var t in tournaments)
            db.Execute("""
                INSERT INTO Tournament (id, legacySourceId, name, date, type, format, gameId, roundCount, progress,
                    location, updatedAt)
                VALUES ($id, $source, $name, unixepoch($date) * 1000, $type, $format, $game, $rounds, 'FINISHED',
                    $location, $now)
                """, tx, ("$id", Guid.NewGuid().ToString("N")), ("$source", t.SourceId), ("$name", t.Name),
                ("$date", t.Date), ("$type", t.Type), ("$format", t.Format), ("$game", t.GameId),
                ("$rounds", t.RoundCount), ("$location", t.Location), ("$now", now));
        tx.Commit();
        return counts;
    }

    private static string Identity(string first, string last, string? ude) => !string.IsNullOrEmpty(ude)
        ? "ude:" + (LegacyTemporary(ude) ? ude.ToLowerInvariant() : ude)
        : $"name:{last.ToLowerInvariant()}|{first.ToLowerInvariant()}";

    private static bool LegacyTemporary(string value) => value.StartsWith("atmp", StringComparison.OrdinalIgnoreCase);
    private static string? Text(SqliteDataReader row, int ordinal) => row.IsDBNull(ordinal) ? null : row.GetString(ordinal);

    [GeneratedRegex(@"^(?:[0-9]{4}[A-Za-z][0-9]{4}|[A-Z][0-9]{8})\z", RegexOptions.CultureInvariant)]
    private static partial Regex TemporaryPattern();
}
