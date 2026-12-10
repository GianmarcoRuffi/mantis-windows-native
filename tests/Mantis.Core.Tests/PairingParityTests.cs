using System.Text.Json;
using Xunit;

namespace Mantis.Core.Tests;

public sealed class PairingParityTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly JsonElement Fixtures = JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "pairing-v2.0.6.json")));

    public static IEnumerable<object[]> Names(string type) =>
        Fixtures.GetProperty(type).EnumerateArray().Select(c => new object[] { c.GetProperty("name").GetString()! });

    [Theory]
    [MemberData(nameof(Names), "swiss")]
    public void SwissReference(string name)
    {
        JsonElement test = Find("swiss", name);
        var draws = new Queue<double>(Value<double[]>(test, "draws"));
        var result = PairingRules.Swiss(Value<PairingPlayer[]>(test, "standings"), draws.Dequeue);
        var expected = test.GetProperty("expected");
        Assert.Equal(Value<Pairing[]>(expected, "pairings"), result.Tables.ToArray());
        Assert.Equal(Value<string>(expected, "method"), result.Method);
        Assert.Equal(Value<bool>(expected, "requiresRepair"), result.RequiresRepair);
        Assert.Empty(draws);
    }

    [Theory]
    [MemberData(nameof(Names), "elimination")]
    public void EliminationReference(string name)
    {
        JsonElement test = Find("elimination", name), tournament = test.GetProperty("tournament");
        int round = Value<int>(tournament, "currentRound");
        var active = tournament.GetProperty("enrollments").EnumerateArray().Where(e => !Value<bool>(e, "dropped"))
            .Select(e => Value<string>(e, "playerId")).ToArray();
        var entrants = PairingRules.EliminationEntrants(round, active, Value<SwissMatch[]>(tournament, "matches"));
        var expected = test.GetProperty("expected");
        var draws = new Queue<double>(Value<double[]>(test, "draws"));
        Assert.Equal(Value<string[]>(expected, "entrants"), entrants);
        Assert.Equal(Value<int>(expected, "roundCount"), round + PairingRules.EliminationRounds(entrants.Length));
        Assert.Equal(Value<Pairing[]>(expected, "pairings"), PairingRules.Elimination(entrants, round == 0, draws.Dequeue));
        Assert.Empty(draws);
    }

    [Theory]
    [MemberData(nameof(Names), "manual")]
    public void ManualReference(string name)
    {
        var test = Find("manual", name);
        var expected = test.GetProperty("expected");
        Assert.Equal(Value<bool>(expected, "valid"),
            ManualPairing.IsValid(Value<ManualPairingDraft[]>(test, "draft"), Value<SwissMatch[]>(test, "matches")));
    }

    [Fact]
    public void Top8Reference()
    {
        var test = Fixtures.GetProperty("top8")[0];
        var expected = test.GetProperty("expected");
        var seeds = Value<string[]>(test, "seededPlayerIds");
        var quarterfinals = PairingRules.QuarterfinalSeeds.Select(pair => new Pairing(seeds[pair.First - 1], seeds[pair.Second - 1]));
        Assert.Equal(Expected("quarterfinals"), quarterfinals);
        Assert.Equal(Expected("semifinals"), PairingRules.NextPlayoff(Value<string[]>(test, "quarterfinalWinners"), 1));
        Assert.Equal(Expected("final"), PairingRules.NextPlayoff(Value<string[]>(test, "semifinalWinners"), 2));
        Pairing[] Expected(string key) => Value<string[][]>(expected, key).Select(pair => new Pairing(pair[0], pair[1])).ToArray();
    }

    private static JsonElement Find(string kind, string name) =>
        Fixtures.GetProperty(kind).EnumerateArray().Single(c => Value<string>(c, "name") == name);

    private static T Value<T>(JsonElement element, string property) => element.GetProperty(property).Deserialize<T>(Json)!;
}
