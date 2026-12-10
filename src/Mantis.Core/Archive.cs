using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Mantis.Core;

public static class Archive
{
    private sealed record Migration(string Name, string Sql, string Checksum, string WindowsChecksum);

    private const string HistorySchema = """
        CREATE TABLE "_prisma_migrations" (
            "id" TEXT PRIMARY KEY NOT NULL,
            "checksum" TEXT NOT NULL,
            "finished_at" DATETIME,
            "migration_name" TEXT NOT NULL,
            "logs" TEXT,
            "rolled_back_at" DATETIME,
            "started_at" DATETIME NOT NULL DEFAULT current_timestamp,
            "applied_steps_count" INTEGER UNSIGNED NOT NULL DEFAULT 0
        )
        """;

    private static readonly string[] ArchiveSuffixes = ["", "-journal", "-wal", "-shm"];
    private static readonly Lazy<Migration[]> Migrations = new(LoadMigrations);
    private static readonly Lazy<string[]> CurrentSchema = new(() => ReferenceSchema(Migrations.Value.Length));

    public static void Create(string destination) => Publish(destination, db =>
    {
        db.Execute(HistorySchema);
        ApplyMigrations(db, 0);
    });

    public static void Import(string source, string destination) => Copy(source, destination, allowUpgrade: true);

    public static void Export(string source, string destination) => Copy(source, destination, allowUpgrade: false);

    public static void Verify(string path)
    {
        using var db = Open(path, SqliteOpenMode.ReadOnly);
        using var transaction = db.BeginTransaction(deferred: true);
        VerifyCurrent(db, transaction);
    }

    private static void Copy(string source, string destination, bool allowUpgrade) => Publish(destination, db =>
    {
        using (var original = Open(source, SqliteOpenMode.ReadOnly))
            original.BackupDatabase(db);
        VerifyIntegrity(db);
        int installed = CheckHistory(db);
        if (installed == Migrations.Value.Length)
            return;
        if (installed == 0)
            throw new InvalidDataException("La cronologia non contiene migrazioni Mantis completate.");
        if (!allowUpgrade)
            throw new InvalidDataException("L’archivio operativo deve avere il formato Mantis 2.0.6.");
        CheckSchema(db, ReferenceSchema(installed));
        ApplyMigrations(db, installed);
    });

    private static void Publish(string destination, Action<SqliteConnection> populate)
    {
        destination = Path.GetFullPath(destination);
        EnsureDestinationIsFree(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var db = Open(temporary, SqliteOpenMode.ReadWriteCreate))
            {
                populate(db);
                // Keep the published archive self-contained, including after a WAL backup.
                db.Execute("PRAGMA journal_mode=DELETE");
                VerifyCurrent(db);
            }
            EnsureDestinationIsFree(destination);
            File.Move(temporary, destination);
        }
        finally
        {
            foreach (string suffix in ArchiveSuffixes)
                File.Delete(temporary + suffix);
        }
    }

    private static void EnsureDestinationIsFree(string path)
    {
        if (ArchiveSuffixes.Any(suffix => File.Exists(path + suffix)))
            throw new IOException("Esiste già un archivio o un file SQLite associato con questo nome.");
    }

    internal static SqliteConnection Open(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            ForeignKeys = true,
            DefaultTimeout = 2,
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void VerifyCurrent(SqliteConnection db, SqliteTransaction? tx = null)
    {
        VerifyIntegrity(db, tx);
        if (CheckHistory(db, tx) != Migrations.Value.Length)
            throw new InvalidDataException("L’archivio deve essere importato per aggiornare il formato.");
        CheckSchema(db, CurrentSchema.Value, tx);
    }

    private static void VerifyIntegrity(SqliteConnection db, SqliteTransaction? tx = null)
    {
        var integrity = db.Read("PRAGMA integrity_check", row => row.GetString(0), tx);
        var violations = db.Read("PRAGMA foreign_key_check", row => row.GetString(0), tx);
        if (integrity.Count != 1 || integrity[0] != "ok" || violations.Count != 0)
            throw new InvalidDataException("Verifica di integrità o delle chiavi esterne SQLite fallita.");
    }

    private static int CheckHistory(SqliteConnection db, SqliteTransaction? tx = null)
    {
        if (db.Read("""
            SELECT name FROM sqlite_schema WHERE type = 'table' AND name = '_prisma_migrations'
            """, row => row.GetString(0), tx).Count != 1)
            throw new InvalidDataException("Archivio privo della cronologia delle migrazioni Mantis.");

        var history = db.Read("""
            SELECT migration_name, checksum, finished_at IS NOT NULL
            FROM _prisma_migrations
            WHERE rolled_back_at IS NULL
            ORDER BY started_at, migration_name
            """, row => (Name: row.GetString(0), Checksum: row.GetString(1), Finished: row.GetBoolean(2)), tx);

        var migrations = Migrations.Value;
        if (history.Count > migrations.Length)
            throw new InvalidDataException("Archivio più recente di Mantis 2.0.6.");
        for (int i = 0; i < history.Count; i++)
        {
            var row = history[i];
            var expected = migrations[i];
            if (!row.Finished || row.Name != expected.Name ||
                (row.Checksum != expected.Checksum && row.Checksum != expected.WindowsChecksum))
                throw new InvalidDataException($"Cronologia Mantis incompatibile alla migrazione {expected.Name}.");
        }
        return history.Count;
    }

    private static void ApplyMigrations(SqliteConnection db, int installed)
    {
        foreach (var migration in Migrations.Value.Skip(installed))
        {
            // The upstream scripts own their transaction boundaries and PRAGMA changes.
            db.Execute(migration.Sql);
            db.Execute("""
                INSERT INTO _prisma_migrations
                    (id, checksum, finished_at, migration_name, started_at, applied_steps_count)
                SELECT $id, $checksum, timestamp, $name, timestamp, 1
                FROM (SELECT max($time, coalesce(max(started_at), $time)) AS timestamp FROM _prisma_migrations)
                """, null, ("$id", Guid.NewGuid().ToString()), ("$checksum", migration.Checksum),
                ("$name", migration.Name),
                ("$time", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        }
    }

    private static string[] ReferenceSchema(int count)
    {
        using var db = Open(":memory:", SqliteOpenMode.Memory);
        db.Execute(HistorySchema);
        foreach (var migration in Migrations.Value.Take(count))
            db.Execute(migration.Sql);
        return ReadSchema(db, null).ToArray();
    }

    private static void CheckSchema(SqliteConnection db, string[] expected, SqliteTransaction? tx = null)
    {
        if (!ReadSchema(db, tx).SequenceEqual(expected))
            throw new InvalidDataException("Schema SQLite diverso dallo schema Mantis corrispondente alla cronologia.");
    }

    private static List<string> ReadSchema(SqliteConnection db, SqliteTransaction? tx) => db.Read("""
        SELECT sql, name FROM sqlite_schema
        WHERE sql IS NOT NULL AND name NOT GLOB 'sqlite_*'
        ORDER BY type, name
        """, row => row.GetString(1) == "_prisma_migrations"
            ? string.Join(' ', row.GetString(0).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            : row.GetString(0).ReplaceLineEndings("\n"), tx);

    private static Migration[] LoadMigrations()
    {
        string Read(string name)
        {
            using var stream = typeof(Archive).Assembly.GetManifestResourceStream("Mantis.Core.Migrations." + name)
                ?? throw new InvalidDataException($"Risorsa di migrazione assente: {name}");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        static string Hash(string sql) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));

        return Read("SHA256SUMS").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            var entry = line.TrimEnd().Split("  ", StringSplitOptions.None);
            string sql = Read(entry[1] + ".sql").ReplaceLineEndings("\n");
            if (Hash(sql) != entry[0])
                throw new InvalidDataException($"Checksum della risorsa SQL non valido: {entry[1]}");
            return new Migration(entry[1], sql, entry[0], Hash(sql.ReplaceLineEndings("\r\n")));
        }).ToArray();
    }
}
