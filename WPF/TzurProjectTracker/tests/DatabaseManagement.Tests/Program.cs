using Microsoft.Data.Sqlite;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

var directory = Path.Combine(Path.GetTempPath(), "ProjectTracker-db-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var active = Path.Combine(directory, "active.db");
    var backup = Path.Combine(directory, "backup.db");
    var restored = Path.Combine(directory, "restored.db");
    DatabaseManagementService.CreateEmptyDatabase(active);
    var empty = DatabaseManagementService.CheckDatabase(active);
    Assert(empty.Projects == 0 && empty.Tasks == 0 && empty.Customers == 0, "New database must contain no starter records");
    Assert(empty.ForeignKeyViolations == 0, "New database must have no FK violations");
    Console.WriteLine("PASS: empty schema and integrity");

    using (var writer = Open(active))
    {
        Execute(writer, "PRAGMA journal_mode=WAL;");
        Execute(writer, "PRAGMA wal_autocheckpoint=0;");
        Execute(writer, "INSERT INTO Projects(Code,Name) VALUES ('W-001','Original');");
        DatabaseManagementService.CopyDatabase(active, backup);
        Execute(writer, "UPDATE Projects SET Name='Changed';");
        DatabaseManagementService.CopyDatabase(backup, restored);
        Assert(ReadName(active) == "Changed", "Restore must not overwrite active data");
        Assert(ReadName(backup) == "Original", "Backup must include committed WAL changes");
        Assert(ReadName(restored) == "Original", "Restore must preserve the backup snapshot");
        Assert(!File.Exists(backup + "-wal") && !File.Exists(backup + "-shm"), "Backup must be a standalone file");
        Assert(DatabaseManagementService.CheckDatabase(restored).Projects == 1, "Restored database must be valid");
        Console.WriteLine("PASS: WAL backup, standalone copy and non-destructive restore");

        AssertThrows<IOException>(() => DatabaseManagementService.CreateEmptyDatabase(active));
        AssertThrows<IOException>(() => DatabaseManagementService.CopyDatabase(active, backup));
        AssertThrows<InvalidOperationException>(() => DatabaseManagementService.CopyDatabase(active, active));
        Assert(ReadName(active) == "Changed" && ReadName(backup) == "Original", "Existing data must survive rejected overwrites");
        Console.WriteLine("PASS: existing destination and active-file overwrite guards");
    }

    var missing = Path.Combine(directory, "missing.db");
    AssertThrows<FileNotFoundException>(() => DatabaseManagementService.CheckDatabase(missing));
    Assert(!File.Exists(missing), "Checking a missing database must not create it");
    var invalid = Path.Combine(directory, "invalid.db");
    File.WriteAllText(invalid, "not a database");
    var invalidOutput = Path.Combine(directory, "invalid-output.db");
    AssertThrows<SqliteException>(() => DatabaseManagementService.CopyDatabase(invalid, invalidOutput));
    Assert(!File.Exists(invalidOutput), "Invalid backup source must not publish an output file");
    var incompatible = Path.Combine(directory, "incompatible.db");
    DatabaseManagementService.CreateEmptyDatabase(incompatible);
    using (var db = Open(incompatible)) Execute(db, "ALTER TABLE Projects DROP COLUMN Name;");
    AssertThrows<SqliteException>(() => DatabaseManagementService.CheckDatabase(incompatible));
    var incompatibleCopy = Path.Combine(directory, "incompatible-copy.db");
    AssertThrows<SqliteException>(() => DatabaseManagementService.CopyDatabase(incompatible, incompatibleCopy));
    Assert(!File.Exists(incompatibleCopy), "Failed staged validation must not publish a copy");
    Assert(!Directory.EnumerateDirectories(directory, ".projecttracker-db-*").Any(), "Staging directories must be removed");
    Console.WriteLine("PASS: invalid/missing/incompatible database handling and cleanup");

    var configPath = Path.Combine(directory, "App.config");
    File.WriteAllText(configPath, $"<configuration><appSettings><add key=\"DatabasePath\" value=\"active.db\"/><add key=\"OtherSetting\" value=\"preserve\"/></appSettings></configuration>");
    var configuration = new DatabaseConfiguration(configPath);
    configuration.SaveDatabasePath(restored);
    Assert(configuration.GetDatabasePath() == restored, "Selected database path must be persisted");
    Assert(File.ReadAllText(configPath).Contains("OtherSetting"), "Unrelated appSettings must be preserved");
    Assert(ReadName(active) == "Changed", "Changing config must not replace original database");
    Console.WriteLine("PASS: configuration persistence");

    // Exercise the real contact repository against a separate temporary database.
    var contactsPath = Path.Combine(directory, "contacts.db");
    DatabaseManagementService.CreateEmptyDatabase(contactsPath);
    var repository = new ProjectRepository(contactsPath);
    repository.Initialize();
    repository.Initialize();
    var first = new ProjectRecord { Name = "First project" };
    var second = new ProjectRecord { Name = "Second project" };
    repository.SaveProject(first);
    repository.SaveProject(second);
    Assert(repository.GetContacts(first.Id).Count == 0, "Projects may have no contacts");
    var contactId = repository.SaveContact(new ContactRecord
    {
        FullName = "Contact one", BusinessName = "Example", EmailAddress = "person@example.com",
        Phone1 = "050-1234567", Phone2 = "+972-2-1234567"
    });
    Assert(repository.GetContacts().Single().Projects.Count == 0, "Contacts may have no projects");
    repository.AssignContact(first.Id, contactId);
    repository.AssignContact(second.Id, contactId);
    AssertThrows<InvalidOperationException>(() => repository.AssignContact(first.Id, contactId));
    var contact = repository.GetContacts(first.Id).Single();
    Assert(contact.Projects.Count == 2 && contact.Id == contactId, "Scoped read must return all assignments");
    contact.FullName = "Edited shared contact";
    repository.SaveContact(contact);
    Assert(repository.GetContacts(first.Id).Single().FullName == "Edited shared contact" &&
           repository.GetContacts(second.Id).Single().FullName == "Edited shared contact", "Shared contact edit must be visible in both projects");
    AssertThrows<InvalidOperationException>(() => repository.SetContactActive(contactId, false));
    using (var direct = Open(contactsPath))
    {
        AssertThrows<SqliteException>(() => Execute(direct, $"UPDATE Contacts SET Active=0 WHERE Id={contactId};"));
        AssertThrows<SqliteException>(() => Execute(direct, $"DELETE FROM Contacts WHERE Id={contactId};"));
    }
    repository.RemoveContactAssignment(first.Id, contactId);
    AssertThrows<InvalidOperationException>(() => repository.SetContactActive(contactId, false));
    repository.RemoveContactAssignment(second.Id, contactId);
    repository.SetContactActive(contactId, false);
    Assert(!repository.GetContacts().Single().Active, "Inactive contact must remain in directory");
    AssertThrows<InvalidOperationException>(() => repository.AssignContact(first.Id, contactId));
    repository.SetContactActive(contactId, true);
    repository.AssignContact(first.Id, contactId);
    var createdInProject = repository.SaveContact(new ContactRecord { FullName = "Created in project" }, second.Id);
    Assert(repository.GetContacts(second.Id).Single().Id == createdInProject, "Create from project must automatically assign");
    var count = repository.GetContacts().Count;
    AssertThrows<InvalidOperationException>(() => repository.SaveContact(new ContactRecord { FullName = "Rollback" }, long.MaxValue));
    Assert(repository.GetContacts().Count == count, "Failed automatic assignment must roll back the contact insert");
    AssertThrows<ArgumentException>(() => repository.SaveContact(new ContactRecord { FullName = "  " }));
    AssertThrows<ArgumentException>(() => repository.SaveContact(new ContactRecord { FullName = "Invalid email", EmailAddress = "not-an-email" }));
    var contactBackup = Path.Combine(directory, "contacts-backup.db");
    repository.Backup(contactBackup);
    var backupRepository = new ProjectRepository(contactBackup);
    Assert(backupRepository.GetContacts(first.Id).Single().Id == contactId &&
           backupRepository.GetContacts(second.Id).Single().Id == createdInProject, "Backup must preserve contacts and links");
    Assert(DatabaseManagementService.CheckDatabase(contactsPath).ForeignKeyViolations == 0, "Contact writes must preserve foreign keys");
    Console.WriteLine("PASS: contact repository, shared edits, assignment guards, soft deletion, atomic creation and backup");
}
finally
{
    SqliteConnection.ClearAllPools();
    Directory.Delete(directory, recursive: true);
}

static SqliteConnection Open(string path)
{
    var connection = new SqliteConnection(new SqliteConnectionStringBuilder
    {
        DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false
    }.ToString());
    connection.Open();
    return connection;
}

static void Execute(SqliteConnection connection, string sql)
{
    using var command = connection.CreateCommand();
    command.CommandText = sql;
    command.ExecuteNonQuery();
}

static string? ReadName(string path)
{
    using var connection = Open(path);
    using var command = connection.CreateCommand();
    command.CommandText = "SELECT Name FROM Projects WHERE Code='W-001';";
    return command.ExecuteScalar() as string;
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void AssertThrows<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}");
}
