using Microsoft.Data.Sqlite;
using Xunit;

namespace Mantis.Core.Tests;

public sealed class ArchiveTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("mantis-test-").FullName;

    [Fact]
    public void CopiesCommittedWalDataWithoutChangingSource()
    {
        var source = Path.Combine(directory, "old.db");
        var target = Path.Combine(directory, "native.db");
        Archive.Create(source);
        using var writer = new SqliteConnection($"Data Source={source};Pooling=False");
        writer.Open();
        using var command = writer.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA wal_autocheckpoint=0;
            INSERT INTO Player (id, firstName, lastName, updatedAt) VALUES ('p', 'Test', 'Uno', 0);
            """;
        command.ExecuteNonQuery();

        // SQLite keeps the WAL writer open with shared access on Windows.
        // Read with matching sharing flags so the test observes the file without
        // requiring the active writer to close or checkpoint it.
        static byte[] ReadShared(string path)
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var output = new MemoryStream();
            input.CopyTo(output);
            return output.ToArray();
        }
        var original = ReadShared(source);
        Archive.Import(source, target);
        Assert.Equal(original, ReadShared(source));
        using var copied = new SqliteConnection($"Data Source={target};Mode=ReadOnly;Pooling=False");
        copied.Open();
        using var query = copied.CreateCommand();
        query.CommandText = "SELECT udeId FROM Player WHERE id = 'p'";
        Assert.NotEmpty(Assert.IsType<string>(query.ExecuteScalar()));
        Assert.Throws<IOException>(() => Archive.Import(source, target));
    }

    [Theory]
    [InlineData("UPDATE _prisma_migrations SET checksum = 'unexpected'")]
    [InlineData("UPDATE _prisma_migrations SET finished_at = NULL")]
    [InlineData("DROP TABLE TournamentSnapshot")]
    [InlineData("ALTER TABLE _prisma_migrations DROP COLUMN logs")]
    [InlineData("INSERT INTO Enrollment (id, playerId, tournamentId) VALUES ('e', 'none', 'missing')")]
    public void RejectsIncompatibleCopyWithoutPublishing(string sql)
    {
        var source = Path.Combine(directory, "old.db");
        var target = Path.Combine(directory, "native.db");
        Archive.Create(source);
        using (var connection = new SqliteConnection($"Data Source={source};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA foreign_keys=OFF; " + sql;
            command.ExecuteNonQuery();
        }

        var original = File.ReadAllBytes(source);
        Assert.Throws<InvalidDataException>(() => Archive.Import(source, target));
        Assert.False(File.Exists(target));
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Theory]
    [InlineData("-wal")]
    [InlineData("-shm")]
    [InlineData("-journal")]
    public void DoesNotPublishBesideSidecarFromAnotherArchive(string suffix)
    {
        var source = Path.Combine(directory, "old.db");
        var target = Path.Combine(directory, "native.db");
        Archive.Create(source);
        File.WriteAllText(target + suffix, "existing data");
        Assert.Throws<IOException>(() => Archive.Import(source, target));
        Assert.False(File.Exists(target));
        Assert.Equal("existing data", File.ReadAllText(target + suffix));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpgradesRecognizedPrefixAndDiscardsFailedMigration(bool invalidDate)
    {
        const string pendingMigration = "20261119010000_rating_conflict";
        var source = Path.Combine(directory, "old.db");
        var target = Path.Combine(directory, "native.db");
        using (var connection = new SqliteConnection($"Data Source={source};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE "_prisma_migrations" (
                    "id" TEXT PRIMARY KEY NOT NULL,
                    "checksum" TEXT NOT NULL,
                    "finished_at" DATETIME,
                    "migration_name" TEXT NOT NULL,
                    "logs" TEXT,
                    "rolled_back_at" DATETIME,
                    "started_at" DATETIME NOT NULL DEFAULT current_timestamp,
                    "applied_steps_count" INTEGER UNSIGNED NOT NULL DEFAULT 0
                );
                """;
            command.ExecuteNonQuery();

            var assembly = typeof(Archive).Assembly;
            using var manifest = new StreamReader(assembly.GetManifestResourceStream("Mantis.Core.Migrations.SHA256SUMS")!);
            while (manifest.ReadLine() is { } line)
            {
                string[] entry = line.Split("  ");
                if (entry[1] == pendingMigration)
                    break;
                using var migration = new StreamReader(assembly.GetManifestResourceStream(
                    $"Mantis.Core.Migrations.{entry[1]}.sql")!);
                command.CommandText = migration.ReadToEnd();
                command.ExecuteNonQuery();
                command.CommandText = """
                    INSERT INTO _prisma_migrations (id, checksum, finished_at, migration_name, started_at)
                    VALUES ($name, $checksum, 1, $name, 1);
                    """;
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$name", entry[1]);
                command.Parameters.AddWithValue("$checksum", entry[0]);
                command.ExecuteNonQuery();
            }
            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO Tournament (id, name, date, updatedAt) VALUES ('old', 'Sintetico', $date, 0)
                """;
            command.Parameters.AddWithValue("$date", invalidDate ? "data impossibile" : "2025-01-02T15:00:00Z");
            command.ExecuteNonQuery();
        }

        var original = File.ReadAllBytes(source);
        if (invalidDate)
        {
            Assert.Throws<SqliteException>(() => Archive.Import(source, target));
            Assert.Equal(new[] { source }, Directory.GetFiles(directory));
        }
        else
        {
            Archive.Import(source, target);
            Archive.Verify(target);
            using var copy = new SqliteConnection($"Data Source={target};Mode=ReadOnly;Pooling=False");
            copy.Open();
            using var query = copy.CreateCommand();
            query.CommandText = "SELECT date FROM Tournament WHERE id = 'old'";
            Assert.Equal(1735776000000L, query.ExecuteScalar());
        }
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    public void Dispose() => Directory.Delete(directory, recursive: true);
}
