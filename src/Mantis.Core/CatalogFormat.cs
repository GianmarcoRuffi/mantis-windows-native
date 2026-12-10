using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Mantis.Core;

public sealed record CatalogPlayer(string FirstName, string LastName, string? UdeId = null)
{
    internal bool ExplicitNullUdeId { get; init; }
}

public sealed record CatalogTournament(string SourceId, string Name, string Date, string Type, string Format,
    int GameId, long RoundCount, string? Location = null)
{
    internal bool ExplicitNullLocation { get; init; }
}

public sealed record CatalogV1(ImmutableArray<CatalogPlayer> Players, ImmutableArray<CatalogTournament> Tournaments)
{
    public int Version => 1;
}

public static class CatalogFormat
{
    public const int MaximumFileBytes = 5 * 1024 * 1024;

    private const long MaximumSafeInteger = 9_007_199_254_740_991L;
    private static readonly char[] TrimCharacters =
        "\t\n\v\f\r \u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000\uFEFF"
            .ToCharArray();

    public static CatalogV1 Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        CheckFileSize(Encoding.UTF8.GetByteCount(json));
        return ParseJson(json);
    }

    public static CatalogV1 Parse(ReadOnlyMemory<byte> utf8Json)
    {
        CheckFileSize(utf8Json.Length);
        return ParseJson(Encoding.UTF8.GetString(utf8Json.Span));
    }

    public static string Serialize(CatalogV1 catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("version", catalog.Version);
            json.WriteStartArray("players");
            foreach (var player in catalog.Players)
            {
                json.WriteStartObject();
                json.WriteString("firstName", player.FirstName);
                json.WriteString("lastName", player.LastName);
                if (player.UdeId is not null || player.ExplicitNullUdeId)
                    json.WriteString("udeId", player.UdeId);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("tournaments");
            foreach (var tournament in catalog.Tournaments)
            {
                json.WriteStartObject();
                json.WriteString("sourceId", tournament.SourceId);
                json.WriteString("name", tournament.Name);
                json.WriteString("date", tournament.Date);
                json.WriteString("type", tournament.Type);
                json.WriteString("format", tournament.Format);
                json.WriteNumber("gameId", tournament.GameId);
                json.WriteNumber("roundCount", tournament.RoundCount);
                if (tournament.Location is not null || tournament.ExplicitNullLocation)
                    json.WriteString("location", tournament.Location);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }

    private static void CheckFileSize(int byteCount)
    {
        if (byteCount > MaximumFileBytes)
            throw new FormatException("Il file supera il limite di 5 MiB.");
    }

    private static CatalogV1 ParseJson(string json)
    {
        // File.text() strips a UTF-8 BOM, while JSON itself does not allow one.
        if (json.StartsWith('\uFEFF'))
            json = json[1..];

        try
        {
            using var document = JsonDocument.Parse(json);
            return ParseCatalog(document.RootElement);
        }
        catch (JsonException exception)
        {
            throw new FormatException("Il file non contiene JSON valido.", exception);
        }
        catch (InvalidOperationException exception)
        {
            // JsonElement reports malformed UTF-16 escape sequences when decoding values.
            throw new FormatException("Il file non contiene JSON valido.", exception);
        }
    }

    private static CatalogV1 ParseCatalog(JsonElement root)
    {
        CheckObject(root, "catalog", "version", "players", "tournaments");
        if (!TryReadNumber(Property(root, "version"), out var version) || version != 1)
            throw new FormatException("Versione catalogo non supportata.");

        var players = Property(root, "players");
        var tournaments = Property(root, "tournaments");
        if (players.ValueKind != JsonValueKind.Array || tournaments.ValueKind != JsonValueKind.Array)
            throw new FormatException("players e tournaments devono essere array.");

        var parsedPlayers = ImmutableArray.CreateBuilder<CatalogPlayer>(players.GetArrayLength());
        foreach (var player in players.EnumerateArray())
            parsedPlayers.Add(ParsePlayer(player, $"players[{parsedPlayers.Count}]"));

        var sourceIds = new HashSet<string>(StringComparer.Ordinal);
        var parsedTournaments = ImmutableArray.CreateBuilder<CatalogTournament>(tournaments.GetArrayLength());
        foreach (var tournament in tournaments.EnumerateArray())
            parsedTournaments.Add(ParseTournament(tournament, $"tournaments[{parsedTournaments.Count}]", sourceIds));

        return new CatalogV1(parsedPlayers.MoveToImmutable(), parsedTournaments.MoveToImmutable());
    }

    private static CatalogPlayer ParsePlayer(JsonElement player, string field)
    {
        CheckObject(player, field, "firstName", "lastName", "udeId");
        var udeId = Property(player, "udeId");
        return new CatalogPlayer(
            RequiredText(Property(player, "firstName"), $"{field}.firstName"),
            RequiredText(Property(player, "lastName"), $"{field}.lastName"),
            OptionalText(udeId, $"{field}.udeId"))
        {
            ExplicitNullUdeId = udeId.ValueKind == JsonValueKind.Null
        };
    }

    private static CatalogTournament ParseTournament(JsonElement tournament, string field, HashSet<string> sourceIds)
    {
        CheckObject(tournament, field, "sourceId", "name", "date", "type", "format", "gameId", "roundCount", "location");
        var sourceId = RequiredText(Property(tournament, "sourceId"), $"{field}.sourceId");
        if (!sourceIds.Add(sourceId))
            throw new FormatException($"sourceId duplicato: {sourceId}.");

        var type = RequiredText(Property(tournament, "type"), $"{field}.type");
        if (type is not ("SWISS" or "SINGLE_ELIM"))
            throw new FormatException($"type non supportato: {type}.");
        var format = RequiredText(Property(tournament, "format"), $"{field}.format");
        if (format is not ("CONSTRUCTED" or "SEALED" or "DRAFT"))
            throw new FormatException($"format non supportato: {format}.");
        if (!TryReadNumber(Property(tournament, "gameId"), out var gameId) || gameId is not (1 or 2))
            throw new FormatException($"{field}.gameId non supportato.");
        if (!TryReadNumber(Property(tournament, "roundCount"), out var roundCount) ||
            roundCount < 1 || roundCount > MaximumSafeInteger || roundCount != Math.Truncate(roundCount))
            throw new FormatException($"{field}.roundCount deve essere un intero positivo.");

        var location = Property(tournament, "location");
        return new CatalogTournament(sourceId,
            RequiredText(Property(tournament, "name"), $"{field}.name"),
            ReadIsoDate(Property(tournament, "date")), type, format, (int)gameId, (long)roundCount,
            OptionalText(location, $"{field}.location"))
        {
            ExplicitNullLocation = location.ValueKind == JsonValueKind.Null
        };
    }

    private static void CheckObject(JsonElement element, string field, params string[] allowedProperties)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new FormatException($"{field} deve essere un oggetto.");
        foreach (var property in element.EnumerateObject())
        {
            if (!allowedProperties.Contains(property.Name, StringComparer.Ordinal))
                throw new FormatException($"{field} contiene campi non consentiti.");
        }
    }

    private static JsonElement Property(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value : default;

    private static string RequiredText(JsonElement value, string field)
    {
        if (value.ValueKind == JsonValueKind.String && value.GetString()!.Trim(TrimCharacters) is { Length: > 0 } text)
            return text;
        throw new FormatException($"{field} deve essere una stringa non vuota.");
    }

    private static string? OptionalText(JsonElement value, string field) =>
        value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : RequiredText(value, field);

    private static bool TryReadNumber(JsonElement value, out double result)
    {
        result = default;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out result);
    }

    private static string ReadIsoDate(JsonElement value)
    {
        var date = RequiredText(value, "date");
        if (date.Length != 10 || date[4] != '-' || date[7] != '-' ||
            !date.AsSpan(0, 4).ContainsOnlyAsciiDigits() || !date.AsSpan(5, 2).ContainsOnlyAsciiDigits() ||
            !date.AsSpan(8, 2).ContainsOnlyAsciiDigits())
            throw new FormatException("date deve usare il formato YYYY-MM-DD.");

        // ECMAScript supports year 0000, which has the same leap-year behavior as 2000.
        var calendarDate = date.StartsWith("0000", StringComparison.Ordinal) ? "2000" + date[4..] : date;
        if (!DateOnly.TryParseExact(calendarDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new FormatException("date non è una data di calendario valida.");
        return date;
    }

    private static bool ContainsOnlyAsciiDigits(this ReadOnlySpan<char> value) =>
        !value.ContainsAnyExceptInRange('0', '9');
}
