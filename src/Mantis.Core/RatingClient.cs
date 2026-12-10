using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Mantis.Core;

public sealed record RatingRow(int Position, string Id, string Name, int Rating, int Wins);
public sealed record RatingPage(RatingRow[] Rows, int Total);
public sealed record RatingPublication(string Status, string Message, int? Revision = null);

public sealed partial class RatingClient(HttpClient http)
{
    public static Uri ServiceAddress { get; } = new("https://mantis-classifica.mantis-circuito.workers.dev/");
    public static IReadOnlyList<string> Tiers { get; } = Array.AsReadOnly(
        new[] { "Local", "Regional", "City Championship", "KoDB", "Finale" });

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public async Task<RatingPage> SearchAsync(string? query, int page, int pageSize, CancellationToken cancellation = default)
    {
        string request = $"/ratings?page={Math.Max(page, 1)}&pageSize={Math.Clamp(pageSize, 1, 50)}&q={Uri.EscapeDataString(query?.Trim() ?? "")}";
        return await http.GetFromJsonAsync<RatingPage>(request, Json, cancellation)
            ?? throw new InvalidDataException("La classifica ha restituito una risposta vuota.");
    }

    public async Task<IReadOnlyList<RatingRow>> ExportAsync(CancellationToken cancellation = default) =>
        await http.GetFromJsonAsync<RatingRow[]>("/ratings/export", Json, cancellation)
            ?? throw new InvalidDataException("La classifica ha restituito una risposta vuota.");

    public async Task<RatingPublication> PublishAsync(string archive, string id, string token, DateOnly date,
        string? submittedTier = null, int? confirmedRevision = null, CancellationToken cancellation = default)
    {
        token = token.Trim();
        if (token.Length is 0 or > 512 || token.Any(char.IsWhiteSpace))
            throw new InvalidDataException("Configura un token valido per la classifica.");
        // The SQLite transaction is complete before a network request can be sent.
        string? body = Prepare(archive, id, date, submittedTier, confirmedRevision);
        if (body is null)
            return new("unchanged", "La classifica contiene già questi risultati.");
        int baseRevision = ParseBody(body)["base"]!.GetValue<int>();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/tournaments");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellation);
        }
        catch (Exception error) when (error is HttpRequestException || (error is OperationCanceledException && !cancellation.IsCancellationRequested))
        {
            return new("retry", "Classifica non raggiungibile. L’invio resta in attesa.");
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                int? revision = await ReadRevision(response, cancellation);
                if (revision is >= 0 && revision != baseRevision)
                    UpdatePending(archive, id, body, "ratingConflict = $revision", revision);
                return new("conflict", "La revisione online è cambiata. Verifica e conferma la rettifica.", revision);
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new("token", "Token della classifica non accettato. L’invio resta in attesa.");
            if ((int)response.StatusCode == 422)
            {
                UpdatePending(archive, id, body, "ratingPending = NULL, ratingConflict = NULL", null);
                string message = await response.Content.ReadAsStringAsync(cancellation);
                return new("rejected", message == "temporary-ude-conflict"
                    ? "Un UDE temporaneo è già in uso. Verifica l’identità del giocatore."
                    : "La classifica ha rifiutato i dati del torneo.");
            }
            if (!response.IsSuccessStatusCode)
                return new("retry", $"Invio rifiutato ({(int)response.StatusCode}). L’invio resta in attesa.");

            int? receipt = await ReadRevision(response, cancellation);
            if (receipt != (long)baseRevision + 1)
                return new("retry", "Ricevuta non valida. L’invio resta in attesa.");
            UpdatePending(archive, id, body,
                "ratingReceipt = $body, ratingConflict = NULL, ratingRevision = $revision, ratingPending = NULL", receipt);
            return new("published", "Risultati pubblicati.", receipt);
        }
    }

    private static async Task<int?> ReadRevision(HttpResponseMessage response, CancellationToken cancellation)
    {
        try
        {
            var receipt = await response.Content.ReadFromJsonAsync<JsonElement>(Json, cancellation);
            return receipt.ValueKind == JsonValueKind.Object && receipt.TryGetProperty("revision", out var revision) &&
                revision.ValueKind == JsonValueKind.Number && revision.TryGetInt32(out int value) ? value : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Prepare(string archive, string id, DateOnly date, string? submittedTier, int? confirmed)
    {
        using var db = Archive.Open(archive);
        using var tx = db.BeginTransaction(deferred: false);
        var state = db.Read("""
            SELECT gameId, progress, ratingTier, ratingRevision, ratingPending, ratingConflict, ratingReceipt
            FROM Tournament WHERE id = $id
            """, row => (Game: row.GetInt32(0), Progress: row.GetString(1), Tier: Text(row, 2),
                Revision: row.GetInt32(3), Pending: Text(row, 4), Conflict: row.IsDBNull(5) ? (int?)null : row.GetInt32(5),
                Receipt: Text(row, 6)), tx, ("$id", id)).SingleOrDefault();
        if (state.Game != 1 || state.Progress != "FINISHED")
            throw new InvalidOperationException("Chiudi prima il torneo Yu-Gi-Oh!.");
        if (state.Pending is not null)
        {
            if (state.Conflict is null)
                return state.Pending;
            if (state.Conflict != confirmed)
                throw new InvalidOperationException("Conferma la revisione online prima di ripubblicare.");
            var payload = ParseBody(state.Pending);
            payload["base"] = state.Conflict.Value;
            string reconciled = payload.ToJsonString(Json);
            db.Execute("UPDATE Tournament SET ratingPending = $body, ratingConflict = NULL, updatedAt = $now WHERE id = $id",
                tx, ("$id", id), ("$body", reconciled), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            tx.Commit();
            return reconciled;
        }

        string? tier = Players.Clean(state.Tier) ?? Players.Clean(submittedTier);
        if (tier is null || !Tiers.Contains(tier, StringComparer.Ordinal))
            throw new InvalidDataException("Scegli una categoria della classifica.");
        var players = db.Read("""
            SELECT p.id, p.lastName || ' ' || p.firstName, p.udeId
            FROM Enrollment e JOIN Player p ON p.id = e.playerId WHERE e.tournamentId = $id ORDER BY p.id
            """, row =>
            {
                string? ude = Text(row, 2);
                var person = new JsonObject
                {
                    ["local"] = row.GetString(0),
                    ["name"] = row.GetString(1),
                    ["official"] = ude is not null && Players.OfficialUde(ude) ? ude : null,
                    ["link"] = "",
                };
                if (ude is not null && CircuitUde().IsMatch(ude))
                    person["temporary"] = ude.ToUpperInvariant();
                return person;
            }, tx, ("$id", id));
        if (players.Count == 0)
            throw new InvalidDataException("Il torneo non ha iscritti.");

        var payloadMatches = db.Read("""
            SELECT roundNumber, tableNumber, player1Id, player2Id, result, isBye
            FROM Match WHERE tournamentId = $id ORDER BY roundNumber, tableNumber, id
            """, row =>
            {
                string outcome = row.GetString(4);
                if (outcome == "PENDING")
                    throw new InvalidDataException($"Risultato mancante al turno {row.GetInt32(0)}.");
                if (row.GetBoolean(5) || row.IsDBNull(3))
                    return null;
                if (row.IsDBNull(2))
                    throw new InvalidDataException("Manca il primo giocatore di un incontro.");
                double score = outcome switch { "P1_WIN" => 1, "P2_WIN" => 0, "DRAW" => 0.5,
                    _ => throw new InvalidDataException("Esito dell’incontro non valido.") };
                return new JsonArray(row.GetString(2), row.GetString(3), score);
            }, tx, ("$id", id)).OfType<JsonArray>().ToList();
        payloadMatches.AddRange(db.Read("""
            SELECT player1Id, player2Id, winnerId FROM PlayoffMatch
            WHERE tournamentId = $id ORDER BY stage, tableNumber
            """, row =>
            {
                var (first, second, winner) = (row.GetString(0), row.GetString(1), Text(row, 2));
                if (winner != first && winner != second)
                    throw new InvalidDataException("Completa gli incontri playoff.");
                return new JsonArray(first, second, winner == first ? 1 : 0);
            }, tx, ("$id", id)));

        var current = new JsonObject
        {
            ["version"] = 1, ["id"] = id, ["tier"] = tier, ["date"] = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["players"] = new JsonArray(players.ToArray()), ["matches"] = new JsonArray(payloadMatches.ToArray()),
            ["base"] = state.Revision,
        };
        if (state.Receipt is not null)
        {
            var previous = ParseBody(state.Receipt);
            string? played = previous["date"]?.GetValue<string>();
            if (played?.Length >= 10)
                previous["date"] = played[..10];
            previous["base"] = state.Revision;
            if (JsonNode.DeepEquals(previous, current))
                return null;
        }
        string body = current.ToJsonString(Json);
        db.Execute("""
            UPDATE Tournament SET ratingTier = $tier, date = $date, ratingPending = $body, updatedAt = $now
            WHERE id = $id
            """, tx, ("$id", id), ("$tier", tier), ("$date", ArchiveDates.Write(date)), ("$body", body),
            ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        tx.Commit();
        return body;
    }

    private static void UpdatePending(string archive, string id, string body, string expression, int? revision)
    {
        using var db = Archive.Open(archive);
        db.Execute($"UPDATE Tournament SET {expression}, updatedAt = $now WHERE id = $id AND ratingPending = $body",
            null, ("$id", id), ("$body", body), ("$revision", revision), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    private static JsonObject ParseBody(string body) => JsonNode.Parse(body) as JsonObject
        ?? throw new InvalidDataException("La ricevuta o l’invio pendente non è valido.");
    private static string? Text(SqliteDataReader row, int ordinal) => row.IsDBNull(ordinal) ? null : row.GetString(ordinal);

    [System.Text.RegularExpressions.GeneratedRegex(@"^[0-9]{4}[A-Za-z][0-9]{4}\z")]
    private static partial System.Text.RegularExpressions.Regex CircuitUde();
}
