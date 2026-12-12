using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Mantis.Core;

public sealed record PlayerProfile(string FirstName, string LastName, string? UdeId = null, bool IsLocal = false,
    string? Address = null, string? City = null, string? State = null, string? PostalCode = null,
    string? Country = null, DateOnly? DateOfBirth = null, string? Gender = null,
    string? PrimaryPhone = null, string? SecondaryPhone = null, string? PrimaryEmail = null, string? SecondaryEmail = null);

public sealed record PlayerEntry(string Id, PlayerProfile Profile)
{
    public string Name => $"{Profile.LastName} {Profile.FirstName}";
    public string? UdeId => Profile.UdeId;
}

public sealed class Players(string archivePath)
{
    private const string Columns = """
        id, firstName, lastName, udeId, isLocal, address, city, state, postalCode, country, dateOfBirth, gender,
        primaryPhone, secondaryPhone, primaryEmail, secondaryEmail
        """;

    public IReadOnlyList<PlayerEntry> List(string? search = null)
    {
        using var db = Archive.Open(archivePath, SqliteOpenMode.ReadOnly);
        var players = db.Read($"SELECT {Columns} FROM Player ORDER BY lastName, firstName, id", ReadPlayer);
        if (string.IsNullOrWhiteSpace(search))
            return players;
        return players.Where(player => player.Name.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
            $"{player.Profile.FirstName} {player.Profile.LastName}".Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
            player.UdeId?.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) == true).ToArray();
    }

    public PlayerEntry Create(PlayerProfile profile)
    {
        using var db = Archive.Open(archivePath);
        using var tx = db.BeginTransaction(deferred: false);
        string id = Insert(db, tx, profile);
        var player = Get(db, tx, id);
        tx.Commit();
        return player;
    }

    public PlayerEntry Update(string id, PlayerProfile profile)
    {
        using var db = Archive.Open(archivePath);
        using var tx = db.BeginTransaction(deferred: false);
        var current = Get(db, tx, id);
        Validate(profile, current.UdeId);
        profile = WithTemporaryId(db, tx, profile);
        db.Execute("""
            UPDATE Player SET firstName = $first, lastName = $last, udeId = $ude, isLocal = $local,
                address = $address, city = $city, state = $state, postalCode = $postal,
                country = $country, dateOfBirth = $birth, gender = $gender, primaryPhone = $phone1,
                secondaryPhone = $phone2, primaryEmail = $email1, secondaryEmail = $email2, updatedAt = $now
            WHERE id = $id
            """, tx, Parameters(id, profile));
        var player = Get(db, tx, id);
        tx.Commit();
        return player;
    }

    internal static string Insert(SqliteConnection db, SqliteTransaction tx, PlayerProfile profile)
    {
        Validate(profile, null);
        profile = WithTemporaryId(db, tx, profile);
        string id = Guid.NewGuid().ToString("N");
        db.Execute("""
            INSERT INTO Player (id, firstName, lastName, udeId, isLocal, address, city, state, postalCode,
                country, dateOfBirth, gender, primaryPhone, secondaryPhone, primaryEmail, secondaryEmail, updatedAt)
            VALUES ($id, $first, $last, $ude, $local, $address, $city, $state, $postal,
                $country, $birth, $gender, $phone1, $phone2, $email1, $email2, $now)
            """, tx, Parameters(id, profile));
        return id;
    }

    private static PlayerEntry Get(SqliteConnection db, SqliteTransaction tx, string id) =>
        db.Read($"SELECT {Columns} FROM Player WHERE id = $id", ReadPlayer, tx, ("$id", id)).SingleOrDefault()
            ?? throw new InvalidOperationException("Giocatore non trovato.");

    private static PlayerEntry ReadPlayer(SqliteDataReader row) => new(row.GetString(0),
        new(row.GetString(1), row.GetString(2), Text(row, 3), row.GetBoolean(4), Text(row, 5), Text(row, 6),
            Text(row, 7), Text(row, 8), Text(row, 9), ArchiveDates.Read(row, 10), Text(row, 11),
            Text(row, 12), Text(row, 13), Text(row, 14), Text(row, 15)));

    private static string? Text(SqliteDataReader row, int ordinal) => row.IsDBNull(ordinal) ? null : row.GetString(ordinal);

    private static void Validate(PlayerProfile profile, string? existingUde)
    {
        if (string.IsNullOrWhiteSpace(profile.FirstName) || string.IsNullOrWhiteSpace(profile.LastName))
            throw new InvalidDataException("Inserisci nome e cognome.");
        string? ude = Clean(profile.UdeId);
        if (ude is not null && ude != existingUde && !OfficialUde(ude))
            throw new InvalidDataException("Inserisci un UDE ID di 9 cifre o un Konami Card Game ID di 10 cifre.");
        if (Clean(profile.Gender) is not (null or "M" or "F"))
            throw new InvalidDataException("Il campo sesso accetta M, F o un valore vuoto.");
    }

    internal static bool OfficialUde(string value) =>
        value.Length is 9 or 10 && value.All(char.IsAsciiDigit);

    internal static bool TemporaryUde(string value) => value.StartsWith("ATMP", StringComparison.OrdinalIgnoreCase);

    internal static string NextTemporaryUde(SqliteConnection db, SqliteTransaction tx, IEnumerable<string>? reserved = null)
    {
        var codes = db.Read("""
            SELECT udeId FROM Player WHERE upper(udeId) GLOB 'ATMP*'
            UNION ALL
            SELECT legacyUdeId FROM Player WHERE upper(legacyUdeId) GLOB 'ATMP*'
            """, row => row.GetString(0), tx);
        long highest = 0;
        foreach (string code in codes.Concat(reserved ?? []))
        {
            if (!TemporaryUde(code))
                continue;
            if (long.TryParse(code.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out long number))
                highest = Math.Max(highest, number);
        }
        if (highest == long.MaxValue)
            throw new InvalidDataException("Numerazione degli UDE temporanei esaurita.");
        return "ATMP" + (highest + 1).ToString("D5", CultureInfo.InvariantCulture);
    }

    private static PlayerProfile WithTemporaryId(SqliteConnection db, SqliteTransaction tx, PlayerProfile profile) =>
        Clean(profile.UdeId) is null ? profile with { UdeId = NextTemporaryUde(db, tx) } : profile;

    internal static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static (string Name, object? Value)[] Parameters(string id, PlayerProfile p) =>
    [
        ("$id", id), ("$first", p.FirstName.Trim()), ("$last", p.LastName.Trim()), ("$ude", Clean(p.UdeId)),
        ("$local", p.IsLocal), ("$address", Clean(p.Address)), ("$city", Clean(p.City)), ("$state", Clean(p.State)),
        ("$postal", Clean(p.PostalCode)), ("$country", Clean(p.Country)),
        ("$birth", p.DateOfBirth is { } birth ? ArchiveDates.Write(birth) : null), ("$gender", Clean(p.Gender)),
        ("$phone1", Clean(p.PrimaryPhone)), ("$phone2", Clean(p.SecondaryPhone)), ("$email1", Clean(p.PrimaryEmail)),
        ("$email2", Clean(p.SecondaryEmail)), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
    ];
}

internal static class ArchiveDates
{
    internal static long Write(DateOnly date) => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
        .ToUnixTimeMilliseconds();

    internal static DateOnly? Read(SqliteDataReader row, int ordinal)
    {
        return row.GetValue(ordinal) switch
        {
            long milliseconds => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime),
            string date when DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var value) => DateOnly.FromDateTime(value.UtcDateTime),
            _ => null,
        };
    }
}
