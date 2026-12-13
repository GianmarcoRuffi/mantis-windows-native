using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Mantis.Core.Tests;

public sealed class RatingClientTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("mantis-rating-test-").FullName;

    [Fact]
    public async Task PersistsPayloadBeforeNetworkRetriesExactBodyAndResolvesRevisionExplicitly()
    {
        string archive = Path.Combine(directory, "fixture.db");
        Archive.Create(archive);
        var tournaments = new SwissTournaments(archive);
        var players = new Players(archive);
        var date = new DateOnly(2026, 11, 22);
        var t = tournaments.Create(new("Torneo rating sintetico", date));
        var one = players.Create(new("Alfa", "Esempio", "123456789", true, Address: "Privato sintetico"));
        var two = players.Create(new("Beta", "Esempio"));
        tournaments.Enroll(t.Id, one.Id);
        tournaments.Enroll(t.Id, two.Id);
        tournaments.Advance(t.Id, 0, () => 0);
        var m = tournaments.Open(t.Id).Matches.Single();
        tournaments.RecordResult(t.Id, 1, m.Id, one.Id);
        tournaments.Close(t.Id);

        var calls = new List<string>();
        var returnValues = new Queue<Func<HttpResponseMessage>>();
        returnValues.Enqueue(() => throw new HttpRequestException("Mock rete assente"));
        returnValues.Enqueue(() => new(HttpStatusCode.Unauthorized));
        returnValues.Enqueue(() => Response(HttpStatusCode.Conflict, """{"revision":2}"""));
        returnValues.Enqueue(() => Response(HttpStatusCode.OK, """{"revision":3}"""));
        using var http = new HttpClient(new FakeHandler(async request =>
        {
            Assert.Equal("/tournaments", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            string body = await request.Content!.ReadAsStringAsync();
            Assert.Equal(body, Scalar(archive, t.Id, "ratingPending"));
            Assert.DoesNotContain("Privato sintetico", body);
            calls.Add(body);
            return returnValues.Dequeue()();
        })) { BaseAddress = new Uri("http://127.0.0.1:12345") };
        var client = new RatingClient(http);

        Assert.Equal("retry", (await client.PublishAsync(archive, t.Id, "synthetic-token", date)).Status);
        Assert.Equal("token", (await client.PublishAsync(archive, t.Id, "synthetic-token", date.AddDays(1))).Status);
        var conflict = await client.PublishAsync(archive, t.Id, "synthetic-token", date);
        Assert.Equal(2, conflict.Revision);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.PublishAsync(archive, t.Id, "synthetic-token", date));
        var accepted = await client.PublishAsync(archive, t.Id, "synthetic-token", date, confirmedRevision: 2);
        Assert.Equal("published", accepted.Status);
        Assert.Equal(3, accepted.Revision);
        Assert.Equal(calls[0], calls[1]);
        Assert.Equal(calls[0], calls[2]);
        var old = JsonNode.Parse(calls[0])!;
        var temporary = old["players"]!.AsArray().Single(p => p!["local"]!.GetValue<string>() == two.Id)!;
        Assert.Null(temporary["official"]);
        Assert.Null(temporary["temporary"]);
        Assert.StartsWith("ATMP", two.UdeId);
        old["base"] = 2;
        Assert.True(JsonNode.DeepEquals(old, JsonNode.Parse(calls[3])));
        Assert.Equal(calls[3], Scalar(archive, t.Id, "ratingReceipt"));
        Assert.Null(Scalar(archive, t.Id, "ratingPending"));
        Assert.Equal("unchanged", (await client.PublishAsync(archive, t.Id, "synthetic-token", date)).Status);
    }

    [LocalWorkerFact]
    public async Task PublishesToIsolatedWorkerWhenRequested()
    {
        string archive = Path.Combine(directory, "worker.db");
        Archive.Create(archive);
        var tournaments = new SwissTournaments(archive);
        var players = new Players(archive);
        var date = new DateOnly(2026, 11, 22);
        var tournament = tournaments.Create(new("Torneo sintetico", date));
        var first = players.Create(new("Alfa", "Esempio", "123456789"));
        var second = players.Create(new("Beta", "Esempio", "123456788"));
        tournaments.Enroll(tournament.Id, first.Id);
        tournaments.Enroll(tournament.Id, second.Id);
        tournaments.Advance(tournament.Id, 0, () => 0);
        var match = tournaments.Open(tournament.Id).Matches.Single();
        tournaments.RecordResult(tournament.Id, 1, match.Id, first.Id);
        tournaments.Close(tournament.Id);
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:8787/") };
        var client = new RatingClient(http);
        Assert.Equal("token", (await client.PublishAsync(archive, tournament.Id, "wrong", date)).Status);
        var result = await client.PublishAsync(archive, tournament.Id, "test", date);
        Assert.Equal("published", result.Status);
        Assert.Equal(1, result.Revision);
        Assert.Null(Scalar(archive, tournament.Id, "ratingPending"));
        Assert.NotNull(Scalar(archive, tournament.Id, "ratingReceipt"));
        Assert.Contains((await client.SearchAsync("Alfa", 1, 25)).Rows, row => row.Name.Contains("Alfa"));
    }

    [LocalWorkerFact]
    public async Task ResolvesWorkerConflictOnlyAfterExplicitRevisionConfirmation()
    {
        string archive = Path.Combine(directory, "worker-conflict.db");
        Archive.Create(archive);
        var tournaments = new SwissTournaments(archive);
        var players = new Players(archive);
        var date = new DateOnly(2026, 11, 22);
        var tournament = tournaments.Create(new("Torneo conflitto sintetico", date));
        var first = players.Create(new("Alfa", "Esempio", "123456789"));
        var second = players.Create(new("Beta", "Esempio", "123456788"));
        tournaments.Enroll(tournament.Id, first.Id);
        tournaments.Enroll(tournament.Id, second.Id);
        tournaments.Advance(tournament.Id, 0, () => 0);
        var match = tournaments.Open(tournament.Id).Matches.Single();
        tournaments.RecordResult(tournament.Id, 1, match.Id, first.Id);
        tournaments.Close(tournament.Id);
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:8787/") };
        var client = new RatingClient(http);

        Assert.Equal("token", (await client.PublishAsync(archive, tournament.Id, "wrong", date)).Status);
        var conflict = await client.PublishAsync(archive, tournament.Id, "test", date);
        Assert.Equal("conflict", conflict.Status);
        Assert.Equal(1, conflict.Revision);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.PublishAsync(archive, tournament.Id, "test", date));

        var published = await client.PublishAsync(archive, tournament.Id, "test", date, confirmedRevision: 1);
        Assert.Equal("published", published.Status);
        Assert.Equal(2, published.Revision);
        Assert.Null(Scalar(archive, tournament.Id, "ratingPending"));
        Assert.NotNull(Scalar(archive, tournament.Id, "ratingReceipt"));
        Assert.Contains((await client.SearchAsync("Alfa", 1, 25)).Rows, row => row.Name.Contains("Alfa"));
    }

    [Fact]
    public async Task UsesPaginatedSearchAndDedicatedExport()
    {
        var paths = new List<string>();
        using var http = new HttpClient(new FakeHandler(request =>
        {
            paths.Add(request.RequestUri!.PathAndQuery);
            string rows = """[{"position":7,"id":"0001X0001","name":"Test Élodie","rating":2510,"wins":1}]""";
            return Task.FromResult(Response(HttpStatusCode.OK,
                paths.Count == 1 ? "{\"rows\":" + rows + ",\"total\":41}" : rows));
        })) { BaseAddress = new Uri("http://127.0.0.1:12345") };
        var client = new RatingClient(http);
        var page = await client.SearchAsync(" Élodie A&B ", 2, 25);
        Assert.Equal(41, page.Total);
        Assert.Equal("Test Élodie", (await client.ExportAsync()).Single().Name);
        Assert.Equal("/ratings?page=2&pageSize=25&q=%C3%89lodie%20A%26B", paths[0]);
        Assert.Equal("/ratings/export", paths[1]);
    }

    private static string? Scalar(string archive, string id, string field)
    {
        using var db = new SqliteConnection($"Data Source={archive};Mode=ReadOnly;Pooling=False");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT {field} FROM Tournament WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string;
    }

    private static HttpResponseMessage Response(HttpStatusCode code, string content) =>
        new(code) { Content = new StringContent(content, Encoding.UTF8, "application/json") };

    private sealed class FakeHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}

internal sealed class LocalWorkerFactAttribute : FactAttribute
{
    public LocalWorkerFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MANTIS_TEST_WORKER") != "1")
            Skip = "Richiede il Worker locale di collaudo; vedere docs/collaudo-prototipo.md.";
    }
}
