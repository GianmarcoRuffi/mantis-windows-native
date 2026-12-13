using System.Text.Json;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Mantis.Core.Tests;

public sealed class SwissTournamentTests : IDisposable
{
    private readonly string path = Directory.CreateTempSubdirectory("mantis-swiss-").FullName;

    [Fact]
    public void TournamentListSummaryIncludesStoredFormat()
    {
        string native = MakeTournament();
        Query(native, "UPDATE Tournament SET format = 'SEALED'");

        var tournament = Assert.Single(new SwissTournaments(native).List());
        var format = typeof(TournamentSummary).GetProperty("Format");

        Assert.NotNull(format);
        Assert.Equal("SEALED", format!.GetValue(tournament));
        Assert.Equal("SWISS - SEALED", tournament.TypeLabel);
        Assert.Equal("1 / 4", tournament.RoundLabel);
    }

    [Fact]
    public void DeleteTournamentRemovesHistoryAndKeepsPlayers()
    {
        string native = MakeTournament();
        Query(native, """
            INSERT INTO Standing (id, playerId, tournamentId, roundNumber, matchPoints, tiebreaker1,
                tiebreaker2, tiebreaker3, gamesLost, rank)
            VALUES ('standing', 'a', 'event', 1, 1, 0, 0, 0, 0, 1);
            INSERT INTO TournamentSnapshot (id, tournamentId, reason, roundNumber, data)
            VALUES ('snapshot', 'event', 'BEFORE_ROUND_START', 1, '{}');
            INSERT INTO PlayoffSeed (id, tournamentId, playerId, seed) VALUES ('seed', 'event', 'a', 1);
            INSERT INTO PlayoffMatch (id, tournamentId, stage, tableNumber, player1Id, player2Id)
            VALUES ('playoff', 'event', 1, 1, 'a', 'b');
            """);

        new SwissTournaments(native).Delete("event");

        Assert.Empty(new SwissTournaments(native).List());
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM Enrollment WHERE tournamentId = 'event'"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM Match WHERE tournamentId = 'event'"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM Standing WHERE tournamentId = 'event'"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM TournamentSnapshot WHERE tournamentId = 'event'"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM TournamentRoundRecovery WHERE tournamentId = 'event'"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM PlayoffSeed WHERE tournamentId = 'event'"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM PlayoffMatch WHERE tournamentId = 'event'"));
        Assert.Equal(4L, Query(native, "SELECT count(*) FROM Player"));
    }

    [Theory]
    [InlineData("published")]
    [InlineData("pending")]
    public void DeleteTournamentRejectsPublishedOrPendingRating(string ratingState)
    {
        string native = MakeTournament();
        Query(native, ratingState == "published"
            ? "UPDATE Tournament SET ratingRevision = 1 WHERE id = 'event'"
            : "UPDATE Tournament SET ratingPending = '{}' WHERE id = 'event'");

        Assert.Throws<InvalidOperationException>(() => new SwissTournaments(native).Delete("event"));

        Assert.Single(new SwissTournaments(native).List());
        Assert.Equal(4L, Query(native, "SELECT count(*) FROM Enrollment WHERE tournamentId = 'event'"));
        Assert.Equal(2L, Query(native, "SELECT count(*) FROM Match WHERE tournamentId = 'event'"));
    }

    [Fact]
    public void LastResultPersistsStandingAndLegacyCheckpoint()
    {
        string? reference = Environment.GetEnvironmentVariable("MANTIS_REFERENCE_DATABASE");
        string native = MakeTournament(reference);
        var service = new SwissTournaments(native);
        var before = service.Open("event");
        Assert.Empty(before.Standings);
        Assert.False(before.RoundFinalized);

        var saved = service.RecordResult("event", 1, "m2", "d");

        var reopened = new SwissTournaments(native).Open("event");
        Assert.True(saved.RoundFinalized);
        Assert.False(saved.CanRecordResults);
        Assert.Equal(reopened.Standings.ToArray(), saved.Standings.ToArray());
        Assert.True(reopened.RoundFinalized);
        Assert.Equal("P2_WIN", reopened.Matches.Single(match => match.Id == "m2").Result);
        Assert.Equal(new[] { "a", "d", "b", "c" }, reopened.Standings.Select(s => s.PlayerId));
        Assert.Equal(new[] { -1, -1, 1, 1 }, reopened.Standings.Select(s => s.Tiebreaker1));
        Assert.Equal(new[] { 1, 1, -1, -1 }, reopened.Standings.Select(s => s.Tiebreaker2));
        Assert.Equal(new[] { 0, 0, 1, 1 }, reopened.Standings.Select(s => s.Tiebreaker3));
        Assert.Equal(4L, Query(native, "SELECT count(*) FROM Standing WHERE roundNumber = 1"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM TournamentRoundRecovery"));
        Assert.Equal("BEFORE_UPDATE_MATCH_RESULT", Query(native, "SELECT reason FROM TournamentSnapshot"));
        using var snapshot = JsonDocument.Parse((string)Query(native, "SELECT data FROM TournamentSnapshot")!);
        Assert.Equal(1, snapshot.RootElement.GetProperty("version").GetInt32());
        Assert.False(snapshot.RootElement.GetProperty("matches")[1].GetProperty("isBye").GetBoolean());
        Assert.Equal("PENDING", snapshot.RootElement.GetProperty("matches")[1].GetProperty("result").GetString());
        Assert.Throws<InvalidOperationException>(() => service.RecordResult("event", 1, "m2", "c"));

        string exported = Path.Combine(path, "export.db");
        Archive.Export(native, exported);
        if (Environment.GetEnvironmentVariable("MANTIS_EXPORTED_DATABASE") is { } integrationExport)
            Archive.Export(native, integrationExport);
        Assert.Equal(reopened.Standings.ToArray(), new SwissTournaments(exported).Open("event").Standings.ToArray());
    }

    [Fact]
    public void ErrorDuringStandingWriteRollsBackResultAndCheckpoint()
    {
        string native = MakeTournament();
        Query(native, """
            CREATE TRIGGER break_standing BEFORE INSERT ON Standing BEGIN
                SELECT RAISE(ABORT, 'fixture write failure');
            END
            """);

        Assert.Throws<SqliteException>(() => new SwissTournaments(native).RecordResult("event", 1, "m2", "d"));
        Assert.Equal("PENDING", Query(native, "SELECT result FROM Match WHERE id = 'm2'"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM TournamentSnapshot"));
        Assert.Equal(1L, Query(native, "SELECT count(*) FROM TournamentRoundRecovery"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM Standing"));
    }

    [Fact]
    public void BusyArchiveLeavesResultAndCheckpointUntouched()
    {
        string native = MakeTournament();
        using (var writer = new SqliteConnection($"Data Source={native};Pooling=False"))
        {
            writer.Open();
            using var competing = writer.BeginTransaction();
            var error = Assert.Throws<SqliteException>(() => new SwissTournaments(native).RecordResult("event", 1, "m2", "d"));
            Assert.Equal(5, error.SqliteErrorCode);
        }
        Assert.Equal("PENDING", Query(native, "SELECT result FROM Match WHERE id = 'm2'"));
        Assert.Equal(0L, Query(native, "SELECT count(*) FROM TournamentSnapshot"));
    }

    private string MakeTournament(string? reference = null)
    {
        string db = Path.Combine(path, "native.db");
        if (reference is not null)
        {
            Archive.Import(reference, db);
            return db;
        }
        Archive.Create(db);
        Query(db, """
            INSERT INTO Player (id, firstName, lastName, udeId, updatedAt) VALUES
            ('a', 'Alfa', 'Test', 'A100000001', 0), ('b', 'Beta', 'Test', 'A100000002', 0),
            ('c', 'Gamma', 'Test', 'A100000003', 0), ('d', 'Delta', 'Test', 'A100000004', 0);
            INSERT INTO Tournament (id, name, currentRound, updatedAt) VALUES ('event', 'Swiss sintetico', 1, 0);
            INSERT INTO Enrollment (id, playerId, tournamentId) VALUES
            ('ea', 'a', 'event'), ('eb', 'b', 'event'), ('ec', 'c', 'event'), ('ed', 'd', 'event');
            INSERT INTO Match (id, tournamentId, roundNumber, tableNumber, player1Id, player2Id, result, gamesWon1)
            VALUES ('m1', 'event', 1, 1, 'a', 'b', 'P1_WIN', 1), ('m2', 'event', 1, 2, 'c', 'd', 'PENDING', 0);
            INSERT INTO TournamentRoundRecovery (id, tournamentId, roundNumber, data, baseline)
            VALUES ('rec', 'event', 1, '{}', 'synthetic');
            """);
        return db;
    }

    private static object? Query(string db, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={db};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    public void Dispose() => Directory.Delete(path, recursive: true);
}
