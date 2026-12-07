using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using Suron.ProjectTracker.Infrastructure;

namespace Suron.ProjectTracker.Data;

public sealed record DatabaseInspection(long Projects, long Tasks, long Customers,
    long FileBytes, long ForeignKeyViolations);

/// <summary>Creates, verifies and copies SQLite databases without replacing any existing file.</summary>
public static class DatabaseManagementService
{
    public static void CreateEmptyDatabase(string destination)
    {
        using var operation = AppLog.Begin("DatabaseManagement.Create", $"destination={destination}");
        try
        {
            PublishNewDatabase(destination, stagingPath =>
            {
                using var connection = Open(stagingPath, SqliteOpenMode.ReadWriteCreate);
                using var transaction = connection.BeginTransaction();
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = ProjectRepository.SqlSchema;
                command.ExecuteNonQuery();
                transaction.Commit();
                SetPortableJournalMode(connection);
            });
            operation.Complete("Empty database created and verified");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public static void CopyDatabase(string sourcePath, string destination)
    {
        using var operation = AppLog.Begin("DatabaseManagement.Copy", $"source={sourcePath}; destination={destination}");
        try
        {
            sourcePath = Path.GetFullPath(sourcePath);
            destination = Path.GetFullPath(destination);
            if (string.Equals(sourcePath, destination, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("יש לבחור קובץ יעד שונה מקובץ המקור.");

            EnsureNewDestination(destination);
            DatabaseConfiguration.ValidateDatabase(sourcePath);
            PublishNewDatabase(destination, stagingPath =>
            {
                using var source = Open(sourcePath, SqliteOpenMode.ReadOnly);
                using var backup = Open(stagingPath, SqliteOpenMode.ReadWriteCreate);
                // SQLite copies a consistent snapshot, including committed changes in the WAL.
                source.BackupDatabase(backup);
                SetPortableJournalMode(backup);
            });
            operation.Complete("Verified standalone database copy published");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public static DatabaseInspection CheckDatabase(string path)
    {
        using var operation = AppLog.Begin("DatabaseManagement.Check", $"path={path}");
        try
        {
            path = Path.GetFullPath(path);
            DatabaseConfiguration.ValidateDatabase(path);
            using var connection = Open(path, SqliteOpenMode.ReadOnly);
            // These projections also reject incompatible databases that only match the table names.
            VerifyRequiredColumns(connection);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check;";
            using (var reader = command.ExecuteReader())
            {
                if (!reader.Read() || !string.Equals(reader.GetString(0), "ok", StringComparison.OrdinalIgnoreCase) || reader.Read())
                    throw new InvalidDataException("בדיקת התקינות של SQLite נכשלה. מסד הנתונים אינו תקין.");
            }

            long violations = 0;
            command.CommandText = "PRAGMA foreign_key_check;";
            using (var reader = command.ExecuteReader())
                while (reader.Read()) violations++;

            command.CommandText = "SELECT (SELECT COUNT(*) FROM Projects), (SELECT COUNT(*) FROM Tasks), (SELECT COUNT(*) FROM Customers);";
            using var counts = command.ExecuteReader();
            if (!counts.Read()) throw new InvalidDataException("לא ניתן לקרוא את נתוני הסיכום של מסד הנתונים.");
            var result = new DatabaseInspection(counts.GetInt64(0), counts.GetInt64(1), counts.GetInt64(2),
                new FileInfo(path).Length, violations);
            operation.Complete($"Integrity check OK; projects={result.Projects}; tasks={result.Tasks}; customers={result.Customers}; foreignKeyViolations={violations}");
            return result;
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    private static void VerifyRequiredColumns(SqliteConnection connection)
    {
        // Keep these required projections aligned with the repository schema.
        string[] projections =
        [
            "SELECT Id, Name FROM Customers LIMIT 0;",
            "SELECT Id, Code, Name, CustomerId, SuronPartNumber, CustomerPartNumber, Quantity, Status, LastNote, CustomerOrderNumber, SuronOrderNumber, DeliveryDate, FollowUpDate, IsActive, OneNoteUrl, CreatedAtUtc, UpdatedAtUtc FROM Projects LIMIT 0;",
            "SELECT Id, Code, ProjectId, Title, AssignedTo, Status, Priority, OpenDate, DueDate, LastNote, CreatedAtUtc, UpdatedAtUtc FROM Tasks LIMIT 0;",
            "SELECT Id, ProjectId, Note, CreatedAtUtc, CreatedBy FROM ProjectUpdates LIMIT 0;",
            "SELECT Id, TaskId, Note, CreatedAtUtc, CreatedBy FROM TaskUpdates LIMIT 0;",
            "SELECT Id, EntityType, EntityId, Action, Description, Actor, CreatedAtUtc FROM ActivityLog LIMIT 0;"
        ];
        foreach (var sql in projections)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
        }
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = false,
            ForeignKeys = true,
            DefaultTimeout = 5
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

    private static void SetPortableJournalMode(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=DELETE;";
        if (!string.Equals(Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture), "delete", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("לא ניתן ליצור קובץ SQLite עצמאי ללא קובצי WAL נלווים.");
    }

    private static void PublishNewDatabase(string destination, Action<string> buildDatabase)
    {
        destination = Path.GetFullPath(destination);
        EnsureNewDestination(destination);
        var directory = Path.GetDirectoryName(destination)!;
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        // Stage on the same volume; a failed copy or check must never leave a final database.
        var stagingDirectory = Path.Combine(directory, ".projecttracker-db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingDirectory);
        try
        {
            var stagingPath = Path.Combine(stagingDirectory, "database.db");
            buildDatabase(stagingPath);
            CheckDatabase(stagingPath);
            if (HasSidecars(stagingPath))
                throw new IOException("קובצי עזר נותרו לצד מסד הנתונים הזמני; הקובץ לא יפורסם.");
            EnsureNewDestination(destination);
            File.Move(stagingPath, destination, overwrite: false);
        }
        finally
        {
            try { Directory.Delete(stagingDirectory, recursive: true); }
            catch (Exception ex)
            {
                AppLog.Warn("DatabaseManagement.Cleanup", $"Unable to remove staging directory={stagingDirectory}", ex);
            }
        }
    }

    private static bool HasSidecars(string path) =>
        File.Exists(path + "-wal") || File.Exists(path + "-shm") || File.Exists(path + "-journal");

    private static void EnsureNewDestination(string path)
    {
        if (File.Exists(path) || Directory.Exists(path) || HasSidecars(path) ||
            path.EndsWith("-wal", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("-shm", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("-journal", StringComparison.OrdinalIgnoreCase))
            throw new IOException("קובץ היעד כבר קיים או שמור לשימוש SQLite. יש לבחור שם קובץ חדש.");
    }
}
