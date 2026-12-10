using System.Text;
using System.Text.Json;
using Xunit;

namespace Mantis.Core.Tests;

public sealed class CatalogFormatTests
{
    private const string Tournament = """
        {"sourceId":"source-01","name":"Evento","date":"2024-02-29","type":"SWISS",
         "format":"CONSTRUCTED","gameId":1,"roundCount":4}
        """;

    [Fact]
    public void NormalizesTextAndAcceptsJavaScriptSafeIntegerSyntax()
    {
        var tournament = Tournament.Replace("source-01", " \\uFEFFsource-01 ")
            .Replace("SWISS", " SINGLE_ELIM ").Replace("CONSTRUCTED", " DRAFT ")
            .Replace("2024-02-29", " 0000-02-29 ").Replace("\"gameId\":1", "\"gameId\":2e0")
            .Replace("\"roundCount\":4", "\"roundCount\":9007199254740991.0");
        var catalog = CatalogFormat.Parse(Wrap(tournament, """
            {"firstName":"  Élie  ","lastName":"\u0085Exemple","udeId":"  AB-123  "}
            """));

        Assert.Equal(1, catalog.Version);
        Assert.Equal(new CatalogPlayer("Élie", "\u0085Exemple", "AB-123"), Assert.Single(catalog.Players));
        Assert.Equal(new CatalogTournament("source-01", "Evento", "0000-02-29", "SINGLE_ELIM", "DRAFT",
            2, 9_007_199_254_740_991L), Assert.Single(catalog.Tournaments));
    }

    [Theory]
    [InlineData("[]", "catalog deve essere un oggetto.")]
    [InlineData("{\"version\":\"1\",\"players\":[],\"tournaments\":[]}", "Versione catalogo non supportata.")]
    [InlineData("{\"version\":1,\"players\":null,\"tournaments\":[]}", "players e tournaments devono essere array.")]
    [InlineData("{\"version\":1,\"players\":[],\"tournaments\":[],\"matches\":[]}", "catalog contiene campi non consentiti.")]
    [InlineData("{", "Il file non contiene JSON valido.")]
    public void RejectsInvalidRoot(string json, string message)
    {
        Assert.Equal(message, Assert.Throws<FormatException>(() => CatalogFormat.Parse(json)).Message);
    }

    [Theory]
    [InlineData("[]", "players[0] deve essere un oggetto.")]
    [InlineData("{\"firstName\":\"   \",\"lastName\":\"Test\"}", "players[0].firstName deve essere una stringa non vuota.")]
    [InlineData("{\"firstName\":\"A\",\"lastName\":\"Test\",\"udeId\":100}", "players[0].udeId deve essere una stringa non vuota.")]
    [InlineData("{\"firstName\":\"A\",\"lastName\":\"Test\",\"id\":\"p1\"}", "players[0] contiene campi non consentiti.")]
    public void RejectsInvalidPlayer(string player, string message)
    {
        Assert.Equal(message, Assert.Throws<FormatException>(() => CatalogFormat.Parse(Wrap(players: player))).Message);
    }

    [Theory]
    [InlineData("\"2024-02-29\"", "\"2023-02-29\"", "date non è una data di calendario valida.")]
    [InlineData("\"2024-02-29\"", "\"2024-2-29\"", "date deve usare il formato YYYY-MM-DD.")]
    [InlineData("\"SWISS\"", "\"swiss\"", "type non supportato: swiss.")]
    [InlineData("\"CONSTRUCTED\"", "\"LIMITED\"", "format non supportato: LIMITED.")]
    [InlineData("\"gameId\":1", "\"gameId\":3", "tournaments[0].gameId non supportato.")]
    [InlineData("\"gameId\":1", "\"gameId\":\"1\"", "tournaments[0].gameId non supportato.")]
    [InlineData("\"roundCount\":4", "\"roundCount\":0", "tournaments[0].roundCount deve essere un intero positivo.")]
    [InlineData("\"roundCount\":4", "\"roundCount\":1.5", "tournaments[0].roundCount deve essere un intero positivo.")]
    [InlineData("\"roundCount\":4", "\"roundCount\":9007199254740992", "tournaments[0].roundCount deve essere un intero positivo.")]
    [InlineData("\"roundCount\":4", "\"roundCount\":1e9999", "tournaments[0].roundCount deve essere un intero positivo.")]
    [InlineData("\"roundCount\":4", "\"roundCount\":4,\"location\":\"  \"", "tournaments[0].location deve essere una stringa non vuota.")]
    [InlineData("\"roundCount\":4", "\"roundCount\":4,\"id\":\"x\"", "tournaments[0] contiene campi non consentiti.")]
    public void RejectsInvalidTournament(string oldValue, string newValue, string message)
    {
        var tournament = Tournament.Replace(oldValue, newValue);
        Assert.Equal(message, Assert.Throws<FormatException>(() => CatalogFormat.Parse(Wrap(tournament))).Message);
    }

    [Fact]
    public void RejectsSourceIdsThatBecomeDuplicatesAfterTrimming()
    {
        var tournaments = Tournament + "," + Tournament.Replace("source-01", " source-01 ");
        Assert.Equal("sourceId duplicato: source-01.",
            Assert.Throws<FormatException>(() => CatalogFormat.Parse(Wrap(tournaments))).Message);
        var withDifferentCase = tournaments.Replace(" source-01 ", " SOURCE-01 ");
        Assert.Equal(2, CatalogFormat.Parse(Wrap(withDifferentCase)).Tournaments.Length);
    }

    [Fact]
    public void SerializationPreservesOptionalFieldPresence()
    {
        var tournaments = Tournament + "," + Tournament.Replace("source-01", "source-02")
            .Replace("\"roundCount\":4", "\"roundCount\":4,\"location\":null");
        var catalog = CatalogFormat.Parse(Wrap(tournaments, """
            {"firstName":"A","lastName":"Test"},
            {"firstName":"B","lastName":"Test","udeId":null},
            {"firstName":"C","lastName":"Test","udeId":"  U1  "}
            """));
        var json = CatalogFormat.Serialize(catalog);

        using var document = JsonDocument.Parse(json);
        var players = document.RootElement.GetProperty("players");
        Assert.False(players[0].TryGetProperty("udeId", out _));
        Assert.Equal(JsonValueKind.Null, players[1].GetProperty("udeId").ValueKind);
        Assert.Equal("U1", players[2].GetProperty("udeId").GetString());
        var exportedTournaments = document.RootElement.GetProperty("tournaments");
        Assert.False(exportedTournaments[0].TryGetProperty("location", out _));
        Assert.Equal(JsonValueKind.Null, exportedTournaments[1].GetProperty("location").ValueKind);
        var reparsed = CatalogFormat.Parse(json);
        Assert.Equal<CatalogPlayer>(catalog.Players, reparsed.Players);
        Assert.Equal<CatalogTournament>(catalog.Tournaments, reparsed.Tournaments);
    }

    [Fact]
    public void ParsesUtf8BomAndEnforcesByteLimit()
    {
        var json = Encoding.UTF8.GetBytes("\uFEFF" + Wrap(players: "{\"firstName\":\"À\",\"lastName\":\"Test\"}"));
        Assert.Equal("À", Assert.Single(CatalogFormat.Parse(json).Players).FirstName);

        var oversized = new byte[5 * 1024 * 1024 + 1];
        Assert.Equal("Il file supera il limite di 5 MiB.",
            Assert.Throws<FormatException>(() => CatalogFormat.Parse(oversized)).Message);
    }

    private static string Wrap(string tournaments = "", string players = "") =>
        $$"""{"version":1e0,"players":[{{players}}],"tournaments":[{{tournaments}}]}""";
}
