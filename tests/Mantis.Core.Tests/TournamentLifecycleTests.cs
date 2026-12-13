using Microsoft.Data.Sqlite;
using Xunit;

namespace Mantis.Core.Tests;

public sealed class TournamentLifecycleTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("mantis-workflow-").FullName;

    [Fact]
    public void SwissResultCorrectionUndoRoundAndRecoveryKeepMatchesAndDerivedState()
    {
        var path = Path.Combine(directory, "fixture.db");
        Archive.Create(path);
        var players = new Players(path);
        var tournaments = new SwissTournaments(path);
        var t = tournaments.Create(new("Torneo sintetico", new DateOnly(2026, 11, 22), AutomaticRounds: true));
        foreach (string name in new[] { "Alfa", "Beta", "Gamma", "Delta" })
            tournaments.Enroll(t.Id, players.Create(new(name, "Esempio")).Id);
        tournaments.Advance(t.Id, 0, () => 0);
        var firstRound = tournaments.Open(t.Id);
        Assert.Equal(3, firstRound.Tournament.RoundCount);
        Assert.Equal(2, firstRound.Matches.Count);
        foreach (var m in firstRound.Matches)
            tournaments.RecordResult(t.Id, 1, m.Id, m.Player1Id!);
        var completed = tournaments.Open(t.Id);
        Assert.True(completed.RoundFinalized);
        var match = completed.Matches[0];
        tournaments.RecordResult(t.Id, 1, match.Id, match.Player2Id!, match.Result, historical: true);

        var corrected = tournaments.Open(t.Id);
        Assert.Equal("P2_WIN", corrected.Matches[0].Result);
        tournaments.Advance(t.Id, 1, () => 0);
        var beforeUndo = tournaments.Open(t.Id);
        tournaments.UndoRound(t.Id, 2, tournaments.Details(t.Id).Checkpoint);
        Assert.Equal(1, tournaments.Open(t.Id).Tournament.CurrentRound);
        var recovery = tournaments.Details(t.Id).RecoveryId;
        Assert.NotNull(recovery);
        tournaments.RecoverRound(t.Id, recovery);
        var restored = tournaments.Open(t.Id);
        Assert.Equal(2, restored.Tournament.CurrentRound);
        Assert.Equal(beforeUndo.Matches.ToArray(), restored.Matches.ToArray());
        Assert.Equal(corrected.Standings.ToArray(), restored.Standings.ToArray());
        Assert.Null(tournaments.Details(t.Id).RecoveryId);

        foreach (var m in restored.Matches.Where(m => m.CanRecordResult))
            tournaments.RecordResult(t.Id, 2, m.Id, m.Player1Id!);

        string? nativeExport = Environment.GetEnvironmentVariable("MANTIS_RECOVERY_EXPORT");
        if (nativeExport is not null)
        {
            tournaments.UndoRound(t.Id, 2, tournaments.Details(t.Id).Checkpoint);
            Archive.Export(path, nativeExport);
        }

        string? legacyRecovery = Environment.GetEnvironmentVariable("MANTIS_LEGACY_RECOVERY");
        if (legacyRecovery is not null)
        {
            string target = Path.Combine(directory, "legacy-recovery.db");
            Archive.Import(legacyRecovery, target);
            var service = new SwissTournaments(target);
            service.RecoverRound("event", service.Details("event").RecoveryId!);
            Assert.Equal(1, service.Open("event").Tournament.CurrentRound);
            Assert.Equal("P1_WIN", service.Open("event").Matches[0].Result);
        }
    }

    [Fact]
    public void UnchangedManualDraftPreservesTechnicalLoss()
    {
        string path = Path.Combine(directory, "manual.db");
        Archive.Create(path);
        var players = new Players(path);
        var tournaments = new SwissTournaments(path);
        var t = tournaments.Create(new("Torneo sintetico", new DateOnly(2026, 11, 22)));
        var entries = Enumerable.Range(1, 5).Select(i => players.Create(new($"Nome {i}", "Esempio"))).ToArray();
        foreach (var player in entries)
            tournaments.Enroll(t.Id, player.Id);
        tournaments.Advance(t.Id, 0, () => 0);
        foreach (var table in tournaments.Open(t.Id).Matches.Where(m => m.CanRecordResult))
            tournaments.RecordResult(t.Id, 1, table.Id, table.Player1Id!);
        tournaments.SetDropped(t.Id, entries[0].Id, true);
        tournaments.Advance(t.Id, 1, () => 0);
        tournaments.SetDropped(t.Id, entries[0].Id, false);

        var state = tournaments.OpenManualPairing(t.Id);
        var lost = state.Matches.Single(m => m.Player1Id == entries[0].Id);
        Assert.Equal("P2_WIN", lost.Result);
        tournaments.SaveManualPairing(t.Id, state.Token, state.Matches.Select(m =>
            new ManualPairingDraft(m.Player1Id!, m.Player2Id, m.TableNumber, m.IsBye, m.Id)).ToArray());
        var reopened = tournaments.Open(t.Id).Matches.Single(m => m.Player1Id == entries[0].Id);
        Assert.Equal(lost, reopened);
    }

    [Fact]
    public void LateEnrollmentAppearsInPreviousCompletedStandings()
    {
        string path = Path.Combine(directory, "late.db");
        Archive.Create(path);
        var players = new Players(path);
        var tournaments = new SwissTournaments(path);
        var t = tournaments.Create(new("Torneo sintetico", new DateOnly(2026, 11, 22)));
        tournaments.Enroll(t.Id, players.Create(new("Alfa", "Esempio")).Id);
        tournaments.Enroll(t.Id, players.Create(new("Beta", "Esempio")).Id);
        tournaments.Advance(t.Id, 0, () => 0);
        var table = tournaments.Open(t.Id).Matches.Single();
        tournaments.RecordResult(t.Id, 1, table.Id, table.Player1Id!);
        string late = players.Create(new("Gamma", "Esempio")).Id;
        tournaments.Enroll(t.Id, late);
        Assert.Equal(0, Assert.Single(tournaments.Open(t.Id).Standings, row => row.PlayerId == late).MatchPoints);
    }

    [Fact]
    public void HistoricSnapshotRestoresQuarterfinalTablesInCurrentSeedOrder()
    {
        string path = Path.Combine(directory, "old-playoffs.db");
        Archive.Create(path);
        var tournaments = new SwissTournaments(path);
        var t = tournaments.Create(new("Torneo sintetico", new DateOnly(2026, 11, 22)));
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                INSERT INTO TournamentSnapshot (id, tournamentId, reason, data)
                VALUES ('old-checkpoint', $id, 'BEFORE_PLAYOFF_RESULT', $json)
                """;
            command.Parameters.AddWithValue("$id", t.Id);
            command.Parameters.AddWithValue("$json", """
                {
                  "tournament":{"currentRound":5,"progress":"ACTIVE","swissFinalized":true,"roundCount":5},
                  "enrollments":[], "matches":[], "standings":[],
                  "playoffSeeds":[
                    {"id":"s1","playerId":"a","seed":1},{"id":"s8","playerId":"h","seed":8},
                    {"id":"s2","playerId":"b","seed":2},{"id":"s7","playerId":"g","seed":7},
                    {"id":"s3","playerId":"c","seed":3},{"id":"s6","playerId":"f","seed":6},
                    {"id":"s4","playerId":"d","seed":4},{"id":"s5","playerId":"e","seed":5}
                  ],
                  "playoffMatches":[
                    {"id":"m1","stage":1,"tableNumber":4,"player1Id":"a","player2Id":"h","winnerId":"h"},
                    {"id":"m2","stage":1,"tableNumber":3,"player1Id":"d","player2Id":"e","winnerId":"d"},
                    {"id":"m3","stage":1,"tableNumber":2,"player1Id":"b","player2Id":"g","winnerId":"g"},
                    {"id":"m4","stage":1,"tableNumber":1,"player1Id":"c","player2Id":"f","winnerId":"c"}
                  ]
                }
                """);
            command.ExecuteNonQuery();
        }

        tournaments.UndoAction(t.Id, "old-checkpoint");
        tournaments.AdvancePlayoffs(t.Id, 1);
        var current = tournaments.Details(t.Id).Playoffs.Where(m => m.Stage == 2).ToArray();
        Assert.Equal(new[] { "h", "g" }, current.Select(m => m.Player1Id));
        Assert.Equal(new[] { "d", "c" }, current.Select(m => m.Player2Id));
    }

    [Fact]
    public void TemporaryUdeUsesLegacySequenceAndPreservesExistingIds()
    {
        string path = Path.Combine(directory, "temporary-ude.db");
        Archive.Create(path);
        var players = new Players(path);
        var first = players.Create(new("Alfa", "Esempio"));
        var second = players.Create(new("Beta", "Esempio"));
        Assert.Equal("ATMP00001", first.UdeId);
        Assert.Equal("ATMP00002", second.UdeId);
        Assert.Equal(first.UdeId, players.Update(first.Id, first.Profile with { City = "Roma" }).UdeId);
        Assert.Equal("123456789", players.Update(first.Id, first.Profile with { UdeId = "123456789" }).UdeId);
        Assert.Equal("ATMP00003", players.Update(second.Id, second.Profile with { UdeId = "" }).UdeId);
        Archive.Verify(path);
        string backup = Path.Combine(directory, "temporary-backup.db");
        Archive.Export(path, backup);
        string reopened = Path.Combine(directory, "temporary-reimport.db");
        Archive.Import(backup, reopened);
        Assert.Equal("ATMP00003", new Players(reopened).List().Single(p => p.Id == second.Id).UdeId);
    }

    [Fact]
    public void CatalogAllocatesTemporaryIdsWithoutReusingLegacyCodes()
    {
        string path = Path.Combine(directory, "catalog-ude.db");
        Archive.Create(path);
        var catalog = new Catalog(path);
        const string input = """
            {"version":1,"players":[{"firstName":"Alfa","lastName":"Test","udeId":"ATMP00002"},
            {"firstName":"Beta","lastName":"Test"}],"tournaments":[]}
            """;
        Assert.Equal(new CatalogCounts(2, 0, 0, 0), catalog.Import(input));
        var players = new Players(path).List();
        Assert.Equal(new[] { "ATMP00003", "ATMP00004" }, players.Select(p => p.UdeId).Order().ToArray());
        Assert.Equal("ATMP00005", new Players(path).Create(new("Gamma", "Test")).UdeId);
        Assert.Equal(new CatalogCounts(0, 2, 0, 0), catalog.Import(input));
        Archive.Verify(path);
    }

    [Fact]
    public void ReimportingExportedCatalogSkipsPlayersWithTemporaryIds()
    {
        string path = Path.Combine(directory, "catalog-roundtrip.db");
        Archive.Create(path);
        var players = new Players(path);
        var original = players.Create(new("Ada", "Esempio"));
        var catalog = new Catalog(path);
        string json = CatalogFormat.Serialize(catalog.Export());

        Assert.False(string.IsNullOrEmpty(original.UdeId));
        Assert.Equal(new CatalogCounts(0, 1, 0, 0), catalog.Preview(json));
        Assert.Equal(new CatalogCounts(0, 1, 0, 0), catalog.Import(json));
        Assert.Equal(original, Assert.Single(players.List()));
    }

    [Fact]
    public void CatalogPreviewAndSecondImportDoNotTouchProfiles()
    {
        string path = Path.Combine(directory, "catalog.db");
        Archive.Create(path);
        var players = new Players(path);
        var person = players.Create(new("Ada", "Esempio", "123456789", true, Address: "Dato locale",
            DateOfBirth: new DateOnly(1990, 5, 6), PrimaryEmail: "fixture@example.test"));
        var catalog = new Catalog(path);
        const string input = """
            {"version":1,"players":[{"firstName":"Ada","lastName":"Riferimento","udeId":"123456789"},
            {"firstName":"Nuovo","lastName":"Contatto","udeId":"2601X9149"}],"tournaments":[
            {"sourceId":"sintetico","name":"Storico","date":"2024-02-29","type":"SWISS","format":"CONSTRUCTED","gameId":1,"roundCount":4}]}
            """;
        Assert.Equal(new CatalogCounts(1, 1, 1, 0), catalog.Preview(input));
        Assert.Single(players.List());
        Assert.Equal(new CatalogCounts(1, 1, 1, 0), catalog.Import(input));
        Assert.Equal(new CatalogCounts(0, 2, 0, 1), catalog.Import(input));
        Assert.Equal(person, players.List().Single(entry => entry.Id == person.Id));
        string json = CatalogFormat.Serialize(catalog.Export());
        Assert.Equal(new CatalogCounts(0, 2, 0, 1), catalog.Preview(json));
        Assert.Equal(new CatalogCounts(0, 2, 0, 1), catalog.Import(json));
        Assert.DoesNotContain("Dato locale", json);
        Assert.DoesNotContain("fixture@example.test", json);
        Assert.Contains("2024-02-29", json);
    }

    [Fact]
    public void TournamentNamesFollowLegacyOrderAcrossTournamentViews()
    {
        string path = Path.Combine(directory, "display-names.db");
        Archive.Create(path);
        var players = new Players(path);
        var tournaments = new SwissTournaments(path);
        var tournament = tournaments.Create(new("Nomi sintetici", new DateOnly(2026, 12, 13)));
        var alpha = players.Create(new("Alfa", "Test"));
        var beta = players.Create(new("Beta", "Test"));
        tournaments.Enroll(tournament.Id, alpha.Id);
        tournaments.Enroll(tournament.Id, beta.Id);

        Assert.Equal("Test Alfa", tournaments.Details(tournament.Id).Enrollments.Single(p => p.Id == alpha.Id).Name);

        tournaments.Advance(tournament.Id, 0, () => 0);
        var match = Assert.Single(tournaments.Open(tournament.Id).Matches);
        string alphaMatchName = match.Player1Id == alpha.Id ? match.Player1! : match.Player2!;
        Assert.Equal("Test Alfa", alphaMatchName);

        tournaments.RecordResult(tournament.Id, 1, match.Id, match.Player1Id!);
        Assert.Equal("Test Alfa", tournaments.Open(tournament.Id).Standings.Single(s => s.PlayerId == alpha.Id).Player);

        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                INSERT INTO PlayoffMatch (id, tournamentId, stage, tableNumber, player1Id, player2Id, winnerId)
                VALUES ('playoff', $id, 1, 1, $alpha, $beta, $alpha)
                """;
            command.Parameters.AddWithValue("$id", tournament.Id);
            command.Parameters.AddWithValue("$alpha", alpha.Id);
            command.Parameters.AddWithValue("$beta", beta.Id);
            command.ExecuteNonQuery();
        }
        Assert.Equal("Test Alfa", tournaments.Details(tournament.Id).Playoffs.Single().Player1);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
