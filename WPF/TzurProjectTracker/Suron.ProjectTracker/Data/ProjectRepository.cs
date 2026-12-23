using System.Globalization;
using System.IO;
using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Suron.ProjectTracker.Models;
using Suron.ProjectTracker.Infrastructure;

namespace Suron.ProjectTracker.Data;

public sealed partial class ProjectRepository
{
    public string DatabasePath { get; }

    public ProjectRepository() : this(new DatabaseConfiguration().GetDatabasePath()) { }

    // Explicit path for isolated integration tests. The normal application constructor
    // still resolves the configured database, and Initialize never creates a missing file.
    internal ProjectRepository(string databasePath) => DatabasePath = Path.GetFullPath(databasePath);

    internal static readonly string SqlSchema = """
        CREATE TABLE IF NOT EXISTS Customers (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL COLLATE NOCASE UNIQUE
        );
        CREATE TABLE IF NOT EXISTS Projects (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Code TEXT NOT NULL UNIQUE,
            Name TEXT NOT NULL DEFAULT '',
            CustomerId INTEGER NULL REFERENCES Customers(Id),
            SuronPartNumber TEXT NOT NULL DEFAULT '',
            CustomerPartNumber TEXT NOT NULL DEFAULT '',
            Quantity REAL NULL,
            Status TEXT NOT NULL DEFAULT '',
            LastNote TEXT NOT NULL DEFAULT '',
            CustomerOrderNumber TEXT NOT NULL DEFAULT '',
            SuronOrderNumber TEXT NOT NULL DEFAULT '',
            DeliveryDate TEXT NULL,
            FollowUpDate TEXT NULL,
            IsActive INTEGER NOT NULL DEFAULT 1 CHECK (IsActive IN (0,1)),
            OneNoteUrl TEXT NOT NULL DEFAULT '',
            CreatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            UpdatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
        );
        CREATE TABLE IF NOT EXISTS Tasks (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Code TEXT NOT NULL UNIQUE,
            ProjectId INTEGER NULL REFERENCES Projects(Id) ON DELETE SET NULL,
            Title TEXT NOT NULL,
            AssignedTo TEXT NOT NULL DEFAULT '',
            Status TEXT NOT NULL DEFAULT 'התחלה',
            Priority TEXT NOT NULL DEFAULT 'בינונית',
            OpenDate TEXT NULL,
            DueDate TEXT NULL,
            LastNote TEXT NOT NULL DEFAULT '',
            CreatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            UpdatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
        );
        CREATE TABLE IF NOT EXISTS ProjectUpdates (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ProjectId INTEGER NOT NULL REFERENCES Projects(Id) ON DELETE CASCADE,
            Note TEXT NOT NULL,
            CreatedAtUtc TEXT NOT NULL,
            CreatedBy TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ProjectFileLinks (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ProjectId INTEGER NOT NULL REFERENCES Projects(Id) ON DELETE CASCADE,
            Target TEXT NOT NULL CHECK (length(trim(Target)) > 0),
            Description TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS IX_ProjectFileLinks_Project ON ProjectFileLinks(ProjectId,Id);
        CREATE TABLE IF NOT EXISTS TaskUpdates (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TaskId INTEGER NOT NULL REFERENCES Tasks(Id) ON DELETE CASCADE,
            Note TEXT NOT NULL,
            CreatedAtUtc TEXT NOT NULL,
            CreatedBy TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ActivityLog (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            EntityType TEXT NOT NULL,
            EntityId INTEGER NOT NULL,
            Action TEXT NOT NULL,
            Description TEXT NOT NULL DEFAULT '',
            Actor TEXT NOT NULL DEFAULT '',
            CreatedAtUtc TEXT NOT NULL
        );
        -- Additive migration: existing projects remain independent until explicitly linked.
        CREATE TABLE IF NOT EXISTS ProjectMasters (
            ProjectId INTEGER PRIMARY KEY REFERENCES Projects(Id) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS ProjectChildren (
            ChildProjectId INTEGER PRIMARY KEY REFERENCES Projects(Id) ON DELETE CASCADE,
            MasterProjectId INTEGER NOT NULL REFERENCES ProjectMasters(ProjectId) ON DELETE RESTRICT,
            CHECK (ChildProjectId <> MasterProjectId)
        );
        CREATE INDEX IF NOT EXISTS IX_ProjectChildren_Master ON ProjectChildren(MasterProjectId);
        CREATE TRIGGER IF NOT EXISTS TR_ProjectMasters_Insert
        BEFORE INSERT ON ProjectMasters
        WHEN NOT EXISTS (SELECT 1 FROM Projects WHERE Id=NEW.ProjectId)
          OR EXISTS (SELECT 1 FROM ProjectChildren WHERE ChildProjectId=NEW.ProjectId)
        BEGIN
            SELECT RAISE(ABORT, 'פרויקט בן אינו יכול להיות פרויקט אב.');
        END;
        CREATE TRIGGER IF NOT EXISTS TR_ProjectChildren_Insert
        BEFORE INSERT ON ProjectChildren
        WHEN NOT EXISTS (SELECT 1 FROM Projects WHERE Id=NEW.ChildProjectId)
          OR NOT EXISTS (SELECT 1 FROM ProjectMasters WHERE ProjectId=NEW.MasterProjectId)
          OR EXISTS (SELECT 1 FROM ProjectMasters WHERE ProjectId=NEW.ChildProjectId)
          OR NEW.ChildProjectId=NEW.MasterProjectId
        BEGIN
            SELECT RAISE(ABORT, 'שיוך פרויקטים אינו תקין. יש לבחור פרויקט אב ופרויקט עצמאי.');
        END;
        -- Roles and links are managed by explicit insert/delete operations.
        CREATE TRIGGER IF NOT EXISTS TR_ProjectMasters_Update
        BEFORE UPDATE ON ProjectMasters
        BEGIN
            SELECT RAISE(ABORT, 'יש להסיר את השיוך הקיים לפני שינויו.');
        END;
        CREATE TRIGGER IF NOT EXISTS TR_ProjectChildren_Update
        BEFORE UPDATE ON ProjectChildren
        BEGIN
            SELECT RAISE(ABORT, 'יש להסיר את השיוך הקיים לפני שינויו.');
        END;
        CREATE TRIGGER IF NOT EXISTS TR_ProjectMasters_Delete
        BEFORE DELETE ON ProjectMasters
        WHEN EXISTS (SELECT 1 FROM ProjectChildren WHERE MasterProjectId=OLD.ProjectId)
        BEGIN
            SELECT RAISE(ABORT, 'יש להסיר את שיוך כל פרויקטי הבן לפני ביטול פרויקט האב.');
        END;
        -- Central contact directory; existing project data is not modified.
        CREATE TABLE IF NOT EXISTS Contacts (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            FullName TEXT NOT NULL CHECK (length(trim(FullName)) > 0),
            EmailAddress TEXT NOT NULL DEFAULT '',
            Phone1 TEXT NOT NULL DEFAULT '',
            Phone2 TEXT NOT NULL DEFAULT '',
            BusinessName TEXT NOT NULL DEFAULT '',
            Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1))
        );
        CREATE TABLE IF NOT EXISTS ProjectContacts (
            ProjectId INTEGER NOT NULL REFERENCES Projects(Id) ON DELETE CASCADE,
            ContactId INTEGER NOT NULL REFERENCES Contacts(Id) ON DELETE RESTRICT,
            PRIMARY KEY (ProjectId, ContactId)
        );
        CREATE INDEX IF NOT EXISTS IX_ProjectContacts_Contact ON ProjectContacts(ContactId,ProjectId);
        CREATE INDEX IF NOT EXISTS IX_Contacts_Active_Name ON Contacts(Active,FullName COLLATE NOCASE);
        CREATE TRIGGER IF NOT EXISTS TR_ProjectContacts_Active_Insert
        BEFORE INSERT ON ProjectContacts
        WHEN NOT EXISTS (SELECT 1 FROM Contacts WHERE Id=NEW.ContactId AND Active=1)
          OR NOT EXISTS (SELECT 1 FROM Projects WHERE Id=NEW.ProjectId)
        BEGIN
            SELECT RAISE(ABORT, 'אפשר לשייך רק איש קשר פעיל לפרויקט קיים.');
        END;
        CREATE TRIGGER IF NOT EXISTS TR_ProjectContacts_Active_Update
        BEFORE UPDATE ON ProjectContacts
        BEGIN
            SELECT RAISE(ABORT, 'יש להסיר את השיוך הקיים לפני שינויו.');
        END;
        CREATE TRIGGER IF NOT EXISTS TR_Contacts_Deactivate
        BEFORE UPDATE OF Active ON Contacts
        WHEN NEW.Active=0 AND EXISTS (SELECT 1 FROM ProjectContacts WHERE ContactId=OLD.Id)
        BEGIN
            SELECT RAISE(ABORT, 'לא ניתן לבטל פעילות של איש קשר המשויך לפרויקטים. יש להסיר את כל השיוכים תחילה.');
        END;
        CREATE TRIGGER IF NOT EXISTS TR_Contacts_NoDelete
        BEFORE DELETE ON Contacts
        BEGIN
            SELECT RAISE(ABORT, 'אין למחוק איש קשר. אפשר לבטל את פעילותו.');
        END;
        CREATE TRIGGER IF NOT EXISTS TR_Contacts_NoReplace
        BEFORE INSERT ON Contacts
        WHEN EXISTS (SELECT 1 FROM Contacts WHERE Id=NEW.Id)
        BEGIN
            SELECT RAISE(ABORT, 'יש לעדכן איש קשר קיים במקום להחליפו.');
        END;
        CREATE INDEX IF NOT EXISTS IX_Projects_Active_FollowUp ON Projects(IsActive, FollowUpDate);
        CREATE INDEX IF NOT EXISTS IX_Projects_Customer ON Projects(CustomerId);
        CREATE INDEX IF NOT EXISTS IX_Tasks_Project_Due ON Tasks(ProjectId, DueDate);
        CREATE INDEX IF NOT EXISTS IX_ProjectUpdates_Project ON ProjectUpdates(ProjectId, CreatedAtUtc DESC);
        CREATE INDEX IF NOT EXISTS IX_ActivityLog_Date ON ActivityLog(CreatedAtUtc DESC);
        """;

    public void Initialize()
    {
        using var operation = AppLog.Begin("Repository.Initialize", $"databasePath={DatabasePath}");
        try
        {
            if (!File.Exists(DatabasePath))
                throw new FileNotFoundException($"קובץ מסד הנתונים לא נמצא או אינו נגיש:\n{DatabasePath}", DatabasePath);

            operation.Stage = "opening existing database";
            using var connection = Open();
            operation.Stage = "initializing schema and SQLite pragmas";
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000; " + SqlSchema;
            cmd.ExecuteNonQuery();
            InitializeOrderSchema(connection);
            operation.Complete("schema initialization finished");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    private SqliteConnection Open()
    {
        using var operation = AppLog.Begin("Repository.Open", $"databasePath={DatabasePath}", "DEBUG");
        try
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWrite,
                ForeignKeys = true,
                Pooling = true
            }.ToString());
            try
            {
                operation.Stage = "opening SQLite connection";
                connection.Open();
                operation.Stage = "setting busy timeout";
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "PRAGMA busy_timeout=5000;";
                cmd.ExecuteNonQuery();
                operation.Complete("connection opened; busy timeout set");
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    private static void Set(SqliteCommand cmd, string name, object? value) =>
        cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);

    private static string DateText(DateTime? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    private static DateTime? ReadDate(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal)) return null;
        var text = reader.GetString(ordinal);
        return DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var result) ? result : null;
    }

    private static DateTime ReadUtc(string value) =>
        DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();

    public List<ProjectRecord> GetProjects()
    {
        using var operation = AppLog.Begin("Repository.GetProjects", "", "DEBUG");
        try
        {
            operation.Stage = "opening read connection";
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT p.Id,p.Code,p.Name,COALESCE(c.Name,''),p.SuronPartNumber,p.CustomerPartNumber,
                       p.Quantity,p.Status,p.LastNote,p.CustomerOrderNumber,p.SuronOrderNumber,
                       p.DeliveryDate,p.FollowUpDate,p.IsActive,p.OneNoteUrl,
                       CASE WHEN m.ProjectId IS NULL THEN 0 ELSE 1 END,h.MasterProjectId,
                       CASE WHEN parent.Id IS NULL THEN '' ELSE parent.Code || ' · ' ||
                           COALESCE(NULLIF(TRIM(parent.Name),''),NULLIF(TRIM(parent.SuronPartNumber),''),
                                    NULLIF(TRIM(pc.Name),''),parent.Code) END
                FROM Projects p LEFT JOIN Customers c ON c.Id=p.CustomerId
                LEFT JOIN ProjectMasters m ON m.ProjectId=p.Id
                LEFT JOIN ProjectChildren h ON h.ChildProjectId=p.Id
                LEFT JOIN Projects parent ON parent.Id=h.MasterProjectId
                LEFT JOIN Customers pc ON pc.Id=parent.CustomerId
                ORDER BY p.IsActive DESC,p.Code COLLATE NOCASE
                """;
            operation.Stage = "executing query";
            using var reader = cmd.ExecuteReader();
            operation.Stage = "mapping query results";
            var results = new List<ProjectRecord>();
            while (reader.Read()) results.Add(new ProjectRecord
            {
                Id = reader.GetInt64(0), Code = reader.GetString(1), Name = reader.GetString(2),
                CustomerName = reader.GetString(3), SuronPartNumber = reader.GetString(4),
                CustomerPartNumber = reader.GetString(5),
                Quantity = reader.IsDBNull(6) ? null : reader.GetDouble(6),
                Status = reader.GetString(7), LastNote = reader.GetString(8),
                CustomerOrderNumber = reader.GetString(9), SuronOrderNumber = reader.GetString(10),
                DeliveryDate = ReadDate(reader, 11), FollowUpDate = ReadDate(reader, 12),
                IsActive = reader.GetInt64(13) != 0, OneNoteUrl = reader.GetString(14),
                IsMaster = reader.GetInt64(15) != 0,
                MasterProjectId = reader.IsDBNull(16) ? null : reader.GetInt64(16),
                MasterProjectLabel = reader.GetString(17)
            });
            operation.Complete($"rows={results.Count}");
            return results;
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public List<TaskRecord> GetTasks()
    {
        using var operation = AppLog.Begin("Repository.GetTasks", "", "DEBUG");
        try
        {
            operation.Stage = "opening read connection";
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT t.Id,t.Code,t.ProjectId,COALESCE(p.Code,''),
                       COALESCE(NULLIF(p.Name,''),NULLIF(p.SuronPartNumber,''),c.Name,''),
                       t.Title,t.AssignedTo,t.Status,t.Priority,t.OpenDate,t.DueDate,t.LastNote,
                       CASE WHEN p.Id IS NULL THEN '—'
                            WHEN m.ProjectId IS NOT NULL THEN 'פרויקט אב'
                            WHEN h.MasterProjectId IS NOT NULL THEN 'פרויקט בן'
                            ELSE 'פרויקט עצמאי' END AS ProjectRole
                FROM Tasks t LEFT JOIN Projects p ON p.Id=t.ProjectId
                LEFT JOIN Customers c ON c.Id=p.CustomerId
                LEFT JOIN ProjectMasters m ON m.ProjectId=p.Id
                LEFT JOIN ProjectChildren h ON h.ChildProjectId=p.Id
                ORDER BY CASE WHEN TRIM(t.Status) IN ('סיום','הושלם / נסגר') THEN 1 ELSE 0 END,
                         CASE WHEN t.DueDate IS NULL THEN 1 ELSE 0 END,t.DueDate,t.Code
                """;
            operation.Stage = "executing query";
            using var reader = cmd.ExecuteReader();
            operation.Stage = "mapping query results";
            var results = new List<TaskRecord>();
            while (reader.Read()) results.Add(new TaskRecord
            {
                Id = reader.GetInt64(0), Code = reader.GetString(1),
                ProjectId = reader.IsDBNull(2) ? null : reader.GetInt64(2),
                ProjectCode = reader.GetString(3), ProjectTitle = reader.GetString(4),
                Title = reader.GetString(5), AssignedTo = reader.GetString(6),
                Status = TrackingRules.NormalizeTaskStatus(reader.GetString(7)), Priority = reader.GetString(8),
                OpenDate = ReadDate(reader, 9), DueDate = ReadDate(reader, 10),
                LastNote = reader.GetString(11), ProjectRole = reader.GetString(12)
            });
            operation.Complete($"rows={results.Count}");
            return results;
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public List<ProjectUpdateRecord> GetProjectUpdates(long projectId, bool includeAll = false)
    {
        using var operation = AppLog.Begin("Repository.GetProjectUpdates", $"projectId={projectId}; includeAll={includeAll}", "DEBUG");
        try
        {
            operation.Stage = "opening read connection";
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT Id,ProjectId,Note,CreatedAtUtc,CreatedBy FROM ProjectUpdates
                WHERE ProjectId=$id ORDER BY CreatedAtUtc DESC,Id DESC
                """ + (includeAll ? "" : " LIMIT 100");
            Set(cmd, "$id", projectId);
            operation.Stage = "executing query";
            using var reader = cmd.ExecuteReader();
            operation.Stage = "mapping query results";
            var results = new List<ProjectUpdateRecord>();
            while (reader.Read()) results.Add(new ProjectUpdateRecord
            {
                Id = reader.GetInt64(0), ProjectId = reader.GetInt64(1),
                Note = reader.GetString(2), CreatedAtUtc = ReadUtc(reader.GetString(3)),
                CreatedBy = reader.GetString(4)
            });
            operation.Complete($"rows={results.Count}");
            return results;
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public List<ProjectFileLinkRecord> GetProjectFileLinks(long projectId)
    {
        using var operation = AppLog.Begin("Repository.GetProjectFileLinks", $"projectId={projectId}", "DEBUG");
        try
        {
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT Id,ProjectId,Target,Description FROM ProjectFileLinks
                WHERE ProjectId=$project ORDER BY Id
                """;
            Set(cmd, "$project", projectId);
            using var reader = cmd.ExecuteReader();
            var results = new List<ProjectFileLinkRecord>();
            while (reader.Read()) results.Add(new ProjectFileLinkRecord
            {
                Id = reader.GetInt64(0), ProjectId = reader.GetInt64(1),
                Target = reader.GetString(2), Description = reader.GetString(3)
            });
            operation.Complete($"rows={results.Count}");
            return results;
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public void SaveProjectFileLink(ProjectFileLinkRecord link)
    {
        ArgumentNullException.ThrowIfNull(link);
        using var operation = AppLog.Begin("Repository.SaveProjectFileLink", $"projectId={link.ProjectId}; linkId={link.Id}");
        try
        {
            if (link.ProjectId <= 0 || link.Id < 0 || !ProjectFileTarget.TryNormalize(link.Target, out var target))
                throw new ArgumentException("יש לבחור פרויקט שמור ונתיב קובץ מלא או קישור HTTP/HTTPS תקין.");
            bool isNew = link.Id == 0;
            var description = link.Description?.Trim() ?? "";
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = isNew ? """
                INSERT INTO ProjectFileLinks(ProjectId,Target,Description)
                VALUES($project,$target,$description)
                """ : """
                UPDATE ProjectFileLinks SET Target=$target,Description=$description
                WHERE Id=$id AND ProjectId=$project
                """;
            Set(cmd, "$project", link.ProjectId);
            Set(cmd, "$target", target);
            Set(cmd, "$description", description);
            if (!isNew) Set(cmd, "$id", link.Id);
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("הקישור לא נמצא בפרויקט זה. יש לרענן את הרשימה.");
            // The link and audit entry commit together. Avoid recording potentially sensitive URLs.
            WriteActivity(connection, tx, "Project", link.ProjectId,
                isNew ? "הוספת קישור לקובץ" : "עדכון קישור לקובץ", "עדכון קישורי הפרויקט");
            tx.Commit();
            operation.Complete("transaction committed");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public void DeleteProjectFileLink(long projectId, long linkId)
    {
        using var operation = AppLog.Begin("Repository.DeleteProjectFileLink", $"projectId={projectId}; linkId={linkId}");
        try
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM ProjectFileLinks WHERE Id=$id AND ProjectId=$project
                """;
            Set(cmd, "$project", projectId);
            Set(cmd, "$id", linkId);
            if (cmd.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("הקישור לא נמצא בפרויקט זה. יש לרענן את הרשימה.");
            WriteActivity(connection, tx, "Project", projectId, "מחיקת קישור לקובץ", $"מזהה קישור: {linkId}");
            tx.Commit();
            operation.Complete("transaction committed");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public List<ActivityRecord> GetActivity()
    {
        using var operation = AppLog.Begin("Repository.GetActivity", "", "DEBUG");
        try
        {
            operation.Stage = "opening read connection";
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT Id,EntityType,EntityId,Action,Description,Actor,CreatedAtUtc
                FROM ActivityLog ORDER BY CreatedAtUtc DESC,Id DESC LIMIT 250
                """;
            operation.Stage = "executing query";
            using var reader = cmd.ExecuteReader();
            operation.Stage = "mapping query results";
            var results = new List<ActivityRecord>();
            while (reader.Read()) results.Add(new ActivityRecord
            {
                Id = reader.GetInt64(0), EntityType = reader.GetString(1),
                EntityId = reader.GetInt64(2), Action = reader.GetString(3),
                Description = reader.GetString(4), Actor = reader.GetString(5),
                CreatedAtUtc = ReadUtc(reader.GetString(6))
            });
            operation.Complete($"rows={results.Count}");
            return results;
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public void SaveProject(ProjectRecord project, bool createAsMaster = false)
    {
        using var operation = AppLog.Begin("Repository.SaveProject", $"id={project?.Id}; isNew={project?.Id == 0}");
        try
        {
            operation.Stage = "opening transaction";
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            operation.Stage = "executing write and activity audit";
            if (createAsMaster && project.Id != 0)
                throw new InvalidOperationException("ניתן לסמן פרויקט חדש כפרויקט אב בשמירה הראשונה בלבד.");
            // A new project and its initial role must be committed together. Keep the caller's
            // unsaved Id/Code unchanged if either write fails.
            var savedProject = project.Id == 0 ? project.Clone() : project;
            SaveProjectInternal(connection, tx, savedProject, "ידני");
            if (createAsMaster)
            {
                using var role = connection.CreateCommand();
                role.Transaction = tx;
                role.CommandText = "INSERT INTO ProjectMasters(ProjectId) VALUES($id)";
                Set(role, "$id", savedProject.Id);
                role.ExecuteNonQuery();
                WriteActivity(connection, tx, "Project", savedProject.Id, "הגדרת פרויקט אב", savedProject.Code);
            }
            operation.Stage = "committing transaction";
            tx.Commit();
            project.Id = savedProject.Id;
            project.Code = savedProject.Code;
            if (createAsMaster) project.IsMaster = true;
            operation.Complete($"transaction committed; id={project.Id}; rows=1; isActive={project.IsActive}");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    /// <summary>Marks an independent project as a master, or removes the role after all children are detached.</summary>
    public void SetMasterProject(long projectId, bool isMaster)
    {
        var sql = isMaster ? """
            INSERT INTO ProjectMasters(ProjectId)
            SELECT Id FROM Projects WHERE Id=$id
              AND NOT EXISTS (SELECT 1 FROM ProjectMasters WHERE ProjectId=$id)
              AND NOT EXISTS (SELECT 1 FROM ProjectChildren WHERE ChildProjectId=$id)
            """ : """
            DELETE FROM ProjectMasters WHERE ProjectId=$id
              AND NOT EXISTS (SELECT 1 FROM ProjectChildren WHERE MasterProjectId=$id)
            """;
        ChangeHierarchy(projectId, null, sql,
            isMaster ? "הגדרת פרויקט אב" : "ביטול הגדרת פרויקט אב",
            isMaster ? "אפשר להגדיר רק פרויקט עצמאי כפרויקט אב. רענן את הנתונים ונסה שוב."
                     : "יש להסיר את שיוך כל פרויקטי הבן לפני ביטול פרויקט האב.");
    }

    /// <summary>Links one existing independent project to an existing master.</summary>
    public void AssignChildProject(long masterProjectId, long childProjectId) =>
        ChangeHierarchy(childProjectId, masterProjectId, """
            INSERT INTO ProjectChildren(ChildProjectId,MasterProjectId)
            SELECT p.Id,m.ProjectId FROM Projects p
            JOIN ProjectMasters m ON m.ProjectId=$master
            WHERE p.Id=$id AND p.Id<>m.ProjectId
              AND NOT EXISTS (SELECT 1 FROM ProjectMasters WHERE ProjectId=p.Id)
              AND NOT EXISTS (SELECT 1 FROM ProjectChildren WHERE ChildProjectId=p.Id)
            """, "שיוך פרויקט בן",
            "ניתן לשייך רק פרויקט עצמאי לפרויקט אב קיים. ייתכן שהשיוך השתנה; רענן ונסה שוב.");

    /// <summary>Removes a specific link, without deleting either project or its records.</summary>
    public void DetachChildProject(long masterProjectId, long childProjectId) =>
        ChangeHierarchy(childProjectId, masterProjectId, """
            DELETE FROM ProjectChildren WHERE ChildProjectId=$id AND MasterProjectId=$master
            """, "הסרת שיוך פרויקט בן", "השיוך כבר אינו קיים. רענן את הנתונים ונסה שוב.");

    private void ChangeHierarchy(long projectId, long? masterProjectId, string sql, string action, string validationMessage)
    {
        using var operation = AppLog.Begin("Repository.ChangeHierarchy", $"projectId={projectId}; masterId={masterProjectId}; action={action}");
        try
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText = sql;
            Set(command, "$id", projectId);
            if (masterProjectId.HasValue) Set(command, "$master", masterProjectId.Value);
            if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException(validationMessage);
            var description = masterProjectId.HasValue
                ? $"מזהה פרויקט בן: {projectId} · מזהה פרויקט אב: {masterProjectId}"
                : $"מזהה פרויקט: {projectId}";
            WriteActivity(connection, tx, "Project", projectId, action, description);
            if (masterProjectId.HasValue)
                WriteActivity(connection, tx, "Project", masterProjectId.Value, action, description);
            tx.Commit();
            operation.Complete("Hierarchy change committed");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    private static long? GetOrCreateCustomer(SqliteConnection connection, SqliteTransaction tx, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = "INSERT OR IGNORE INTO Customers(Name) VALUES($name)";
            Set(insert, "$name", name);
            insert.ExecuteNonQuery();
        }
        using var select = connection.CreateCommand();
        select.Transaction = tx;
        select.CommandText = "SELECT Id FROM Customers WHERE Name=$name COLLATE NOCASE";
        Set(select, "$name", name);
        return Convert.ToInt64(select.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string NextCode(SqliteConnection connection, SqliteTransaction tx, string table, string prefix)
    {
        // The table name is a fixed internal value, never external input.
        if (table != "Projects" && table != "Tasks") throw new ArgumentException("Invalid table");
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT Code FROM {table} WHERE Code LIKE $prefix";
        Set(cmd, "$prefix", prefix + "%");
        long max = 0;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var value = reader.GetString(0);
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(value[prefix.Length..], out var n) && n > max) max = n;
        }
        return prefix + (max + 1).ToString("D3", CultureInfo.InvariantCulture);
    }

    private static void SaveProjectInternal(SqliteConnection connection, SqliteTransaction tx,
        ProjectRecord project, string origin)
    {
        var isNew = project.Id == 0;
        if (string.IsNullOrWhiteSpace(project.Code)) project.Code = NextCode(connection, tx, "Projects", "W-");
        var customerId = GetOrCreateCustomer(connection, tx, project.CustomerName);
        string oldNote = "";
        string oldStatus = "";
        bool oldActive = false;
        if (!isNew)
        {
            using var oldCmd = connection.CreateCommand();
            oldCmd.Transaction = tx;
            oldCmd.CommandText = "SELECT LastNote,Status,IsActive FROM Projects WHERE Id=$id";
            Set(oldCmd, "$id", project.Id);
            using var reader = oldCmd.ExecuteReader();
            if (!reader.Read()) throw new InvalidOperationException("הפרויקט לא נמצא.");
            oldNote = reader.GetString(0);
            oldStatus = reader.GetString(1);
            oldActive = reader.GetInt64(2) != 0;
        }
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = isNew ? """
            INSERT INTO Projects(Code,Name,CustomerId,SuronPartNumber,CustomerPartNumber,Quantity,
               Status,LastNote,CustomerOrderNumber,SuronOrderNumber,DeliveryDate,FollowUpDate,IsActive,OneNoteUrl)
            VALUES($code,$name,$customer,$suronPart,$customerPart,$qty,$status,$note,$customerOrder,
               $suronOrder,$delivery,$followup,$active,$onenote)
            """ : """
            UPDATE Projects SET Name=$name,CustomerId=$customer,SuronPartNumber=$suronPart,
               CustomerPartNumber=$customerPart,Quantity=$qty,Status=$status,LastNote=$note,
               CustomerOrderNumber=$customerOrder,SuronOrderNumber=$suronOrder,DeliveryDate=$delivery,
               FollowUpDate=$followup,IsActive=$active,OneNoteUrl=$onenote,
               UpdatedAtUtc=strftime('%Y-%m-%dT%H:%M:%fZ','now')
            WHERE Id=$id
            """;
        if (isNew) Set(cmd, "$code", project.Code);
        else Set(cmd, "$id", project.Id);
        Set(cmd, "$name", project.Name.Trim());
        Set(cmd, "$customer", customerId);
        Set(cmd, "$suronPart", project.SuronPartNumber.Trim());
        Set(cmd, "$customerPart", project.CustomerPartNumber.Trim());
        Set(cmd, "$qty", project.Quantity);
        Set(cmd, "$status", project.Status);
        Set(cmd, "$note", project.LastNote);
        Set(cmd, "$customerOrder", project.CustomerOrderNumber.Trim());
        Set(cmd, "$suronOrder", project.SuronOrderNumber.Trim());
        Set(cmd, "$delivery", project.DeliveryDate.HasValue ? DateText(project.DeliveryDate) : null);
        Set(cmd, "$followup", project.FollowUpDate.HasValue ? DateText(project.FollowUpDate) : null);
        Set(cmd, "$active", project.IsActive ? 1 : 0);
        Set(cmd, "$onenote", project.OneNoteUrl.Trim());
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("לא ניתן לשמור את הפרויקט.");
        if (isNew) project.Id = LastInsertedId(connection, tx);

        if (!string.IsNullOrWhiteSpace(project.LastNote) &&
            (isNew || !string.Equals(oldNote, project.LastNote, StringComparison.Ordinal)))
        {
            using var update = connection.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                INSERT INTO ProjectUpdates(ProjectId,Note,CreatedAtUtc,CreatedBy)
                VALUES($project,$note,$at,$by)
                """;
            Set(update, "$project", project.Id);
            Set(update, "$note", project.LastNote);
            Set(update, "$at", DateTime.UtcNow.ToString("O"));
            Set(update, "$by", origin == "Excel" ? "Excel import" : Environment.UserName);
            update.ExecuteNonQuery();
        }
        WriteActivity(connection, tx, "Project", project.Id, origin == "Excel" ? "ייבוא" : isNew ? "יצירה" : "עדכון",
            $"{project.Code} · {project.DisplayTitle}");
        if (!isNew && !string.Equals(oldStatus, project.Status, StringComparison.Ordinal))
            WriteActivity(connection, tx, "Project", project.Id, "שינוי סטטוס",
                $"{project.Code}: {oldStatus} ← {project.Status}");
        if (!isNew && oldActive != project.IsActive)
            WriteActivity(connection, tx, "Project", project.Id, "שינוי פעילות",
                $"{project.Code}: {(oldActive ? "פעיל" : "לא פעיל")} ← {project.ActiveLabel}");
    }

    public void SaveTask(TaskRecord task)
    {
        using var operation = AppLog.Begin("Repository.SaveTask", $"id={task?.Id}; isNew={task?.Id == 0}");
        try
        {
            if (string.IsNullOrWhiteSpace(task.Title)) throw new ArgumentException("נדרש תיאור משימה.");
            operation.Stage = "opening transaction";
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            operation.Stage = "executing write and activity audit";
            SaveTaskInternal(connection, tx, task, "ידני");
            operation.Stage = "committing transaction";
            tx.Commit();
            operation.Complete($"transaction committed; id={task.Id}; projectId={task.ProjectId}; rows=1");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    private static void SaveTaskInternal(SqliteConnection connection, SqliteTransaction tx, TaskRecord task, string origin)
    {
        task.Status = TrackingRules.NormalizeTaskStatus(task.Status);
        var isNew = task.Id == 0;
        if (string.IsNullOrWhiteSpace(task.Code)) task.Code = NextCode(connection, tx, "Tasks", "T-");
        string oldNote = "";
        string oldStatus = "";
        if (!isNew)
        {
            using var old = connection.CreateCommand();
            old.Transaction = tx;
            old.CommandText = "SELECT LastNote,Status FROM Tasks WHERE Id=$id";
            Set(old, "$id", task.Id);
            using var reader = old.ExecuteReader();
            if (!reader.Read()) throw new InvalidOperationException("המשימה לא נמצאה.");
            oldNote = reader.GetString(0);
            oldStatus = reader.GetString(1);
        }
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = isNew ? """
            INSERT INTO Tasks(Code,ProjectId,Title,AssignedTo,Status,Priority,OpenDate,DueDate,LastNote)
            VALUES($code,$project,$title,$assigned,$status,$priority,$open,$due,$note)
            """ : """
            UPDATE Tasks SET ProjectId=$project,Title=$title,AssignedTo=$assigned,Status=$status,
                 Priority=$priority,OpenDate=$open,DueDate=$due,LastNote=$note,
                 UpdatedAtUtc=strftime('%Y-%m-%dT%H:%M:%fZ','now') WHERE Id=$id
            """;
        if (isNew) Set(cmd, "$code", task.Code);
        else Set(cmd, "$id", task.Id);
        Set(cmd, "$project", task.ProjectId);
        Set(cmd, "$title", task.Title.Trim());
        Set(cmd, "$assigned", task.AssignedTo.Trim());
        Set(cmd, "$status", task.Status);
        Set(cmd, "$priority", task.Priority);
        Set(cmd, "$open", task.OpenDate.HasValue ? DateText(task.OpenDate) : null);
        Set(cmd, "$due", task.DueDate.HasValue ? DateText(task.DueDate) : null);
        Set(cmd, "$note", task.LastNote);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("לא ניתן לשמור את המשימה.");
        if (isNew) task.Id = LastInsertedId(connection, tx);
        if (!string.IsNullOrWhiteSpace(task.LastNote) &&
            (isNew || !string.Equals(oldNote, task.LastNote, StringComparison.Ordinal)))
        {
            using var update = connection.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                INSERT INTO TaskUpdates(TaskId,Note,CreatedAtUtc,CreatedBy)
                VALUES($task,$note,$at,$by)
                """;
            Set(update, "$task", task.Id);
            Set(update, "$note", task.LastNote);
            Set(update, "$at", DateTime.UtcNow.ToString("O"));
            Set(update, "$by", origin == "Excel" ? "Excel import" : Environment.UserName);
            update.ExecuteNonQuery();
        }
        WriteActivity(connection, tx, "Task", task.Id, origin == "Excel" ? "ייבוא" : isNew ? "יצירה" : "עדכון",
            $"{task.Code} · {task.Title}");
        if (!isNew && !string.Equals(TrackingRules.NormalizeTaskStatus(oldStatus), task.Status, StringComparison.Ordinal))
            WriteActivity(connection, tx, "Task", task.Id, "שינוי סטטוס",
                $"{task.Code}: {oldStatus} ← {task.Status}");
    }

    private static long LastInsertedId(SqliteConnection connection, SqliteTransaction tx)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT last_insert_rowid()";
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void DeleteTask(long taskId)
    {
        using var operation = AppLog.Begin("Repository.DeleteTask", $"taskId={taskId}");
        try
        {
            operation.Stage = "opening transaction";
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            operation.Stage = "executing write and activity audit";
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM Tasks WHERE Id=$id";
            Set(cmd, "$id", taskId);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("המשימה לא נמצאה.");
            WriteActivity(connection, tx, "Task", taskId, "מחיקה", "משימה נמחקה");
            operation.Stage = "committing transaction";
            tx.Commit();
            operation.Complete("transaction committed; rows=1");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    private static void WriteActivity(SqliteConnection connection, SqliteTransaction tx,
        string entityType, long entityId, string action, string description)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO ActivityLog(EntityType,EntityId,Action,Description,Actor,CreatedAtUtc)
            VALUES($type,$id,$action,$description,$actor,$at)
            """;
        Set(cmd, "$type", entityType);
        Set(cmd, "$id", entityId);
        Set(cmd, "$action", action);
        Set(cmd, "$description", description);
        Set(cmd, "$actor", Environment.UserName);
        Set(cmd, "$at", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public void Backup(string destination)
    {
        using var operation = AppLog.Begin("Repository.Backup", $"destination={destination}");
        try
        {
            operation.Stage = "creating verified SQLite snapshot";
            DatabaseManagementService.CopyDatabase(DatabasePath, destination);
            operation.Complete("SQLite backup completed");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public (int Projects, int Tasks) ImportExcel(string path)
    {
        using var operation = AppLog.Begin("Repository.ImportExcel", $"filePath={path}");
        try
        {
            operation.Stage = "opening Excel workbook";
            // Parsing takes place before the transaction, so an invalid workbook does not partially import.
            using var workbook = new XLWorkbook(path);
            var projectSheet = workbook.Worksheet("פרטי עבודות");
            var taskSheet = workbook.Worksheet("משימות שוטפות");
            var parsedProjects = new List<ProjectRecord>();
            var parsedTasks = new List<TaskRecord>();

            var lastProjectRow = projectSheet.LastRowUsed()?.RowNumber() ?? 4;
            for (var row = 5; row <= lastProjectRow; row++)
            {
                operation.Stage = $"parsing project row {row}";
                var r = projectSheet.Row(row);
                if (!Enumerable.Range(2, 13).Any(c => !r.Cell(c).IsEmpty())) continue;
                var code = r.Cell(1).GetString().Trim();
                if (string.IsNullOrWhiteSpace(code))
                    throw new InvalidDataException($"חסר מזהה פרויקט בשורה {row}.");
                parsedProjects.Add(new ProjectRecord
                {
                    Code = code, Name = r.Cell(2).GetString(), CustomerName = r.Cell(3).GetString(),
                    SuronPartNumber = r.Cell(4).GetString(), CustomerPartNumber = r.Cell(5).GetString(),
                    Quantity = ExcelNumber(r.Cell(6)), Status = r.Cell(7).GetString(),
                    LastNote = r.Cell(8).GetString(), CustomerOrderNumber = r.Cell(9).GetString(),
                    SuronOrderNumber = r.Cell(10).GetString(), DeliveryDate = ExcelDate(r.Cell(11)),
                    FollowUpDate = ExcelDate(r.Cell(12)), IsActive = r.Cell(13).GetString().Trim() == "פעיל",
                    OneNoteUrl = r.Cell(14).GetString()
                });
            }

            var lastTaskRow = taskSheet.LastRowUsed()?.RowNumber() ?? 4;
            for (var row = 5; row <= lastTaskRow; row++)
            {
                operation.Stage = $"parsing task row {row}";
                var r = taskSheet.Row(row);
                if (string.IsNullOrWhiteSpace(r.Cell(5).GetString())) continue;
                parsedTasks.Add(new TaskRecord
                {
                    Code = r.Cell(1).GetString().Trim(), ProjectCode = r.Cell(2).GetString().Trim(),
                    Title = r.Cell(5).GetString(), AssignedTo = r.Cell(6).GetString(),
                    Status = r.Cell(7).GetString(), Priority = r.Cell(8).GetString(),
                    OpenDate = ExcelDate(r.Cell(9)), DueDate = ExcelDate(r.Cell(10)),
                    LastNote = r.Cell(11).GetString()
                });
            }

            AppLog.Info("Repository.ImportExcel", $"Workbook parsed; projects={parsedProjects.Count}; tasks={parsedTasks.Count}");
            operation.Stage = "opening import transaction";
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            var projectIndex = 0;
            foreach (var p in parsedProjects)
            {
                operation.Stage = $"upserting project {++projectIndex}/{parsedProjects.Count}; id={p.Id}";
                using var lookup = connection.CreateCommand();
                lookup.Transaction = tx;
                lookup.CommandText = "SELECT Id FROM Projects WHERE Code=$code";
                Set(lookup, "$code", p.Code);
                var existingId = lookup.ExecuteScalar();
                if (existingId != null) p.Id = Convert.ToInt64(existingId, CultureInfo.InvariantCulture);
                SaveProjectInternal(connection, tx, p, "Excel");
            }
            var taskIndex = 0;
            foreach (var task in parsedTasks)
            {
                operation.Stage = $"upserting task {++taskIndex}/{parsedTasks.Count}; id={task.Id}";
                if (!string.IsNullOrEmpty(task.ProjectCode))
                {
                    using var lookupProject = connection.CreateCommand();
                    lookupProject.Transaction = tx;
                    lookupProject.CommandText = "SELECT Id FROM Projects WHERE Code=$code";
                    Set(lookupProject, "$code", task.ProjectCode);
                    var projectId = lookupProject.ExecuteScalar();
                    if (projectId is null) throw new InvalidDataException($"משימה {task.Code}: הפרויקט {task.ProjectCode} לא נמצא.");
                    task.ProjectId = Convert.ToInt64(projectId, CultureInfo.InvariantCulture);
                }
                if (!string.IsNullOrWhiteSpace(task.Code))
                {
                    using var lookupTask = connection.CreateCommand();
                    lookupTask.Transaction = tx;
                    lookupTask.CommandText = "SELECT Id FROM Tasks WHERE Code=$code";
                    Set(lookupTask, "$code", task.Code);
                    var existing = lookupTask.ExecuteScalar();
                    if (existing != null) task.Id = Convert.ToInt64(existing, CultureInfo.InvariantCulture);
                }
                SaveTaskInternal(connection, tx, task, "Excel");
            }
            operation.Stage = "committing import transaction";
            tx.Commit();
            operation.Complete($"transaction committed; projects={parsedProjects.Count}; tasks={parsedTasks.Count}");
            return (parsedProjects.Count, parsedTasks.Count);
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    private static DateTime? ExcelDate(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        if (cell.TryGetValue<DateTime>(out var date)) return date.Date;
        if (DateTime.TryParse(cell.GetString(), CultureInfo.CurrentCulture, DateTimeStyles.None, out date))
            return date.Date;
        throw new InvalidDataException($"תאריך לא תקין בתא {cell.Address}.");
    }

    private static double? ExcelNumber(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        if (cell.TryGetValue<double>(out var number)) return number;
        if (double.TryParse(cell.GetString(), NumberStyles.Number, CultureInfo.CurrentCulture, out number)) return number;
        throw new InvalidDataException($"כמות לא תקינה בתא {cell.Address}.");
    }
}
