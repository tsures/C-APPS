using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Data;

public sealed partial class ProjectRepository
{
    /// <summary>Reads centralized contacts and all their project associations in one snapshot.</summary>
    public List<ContactRecord> GetContacts(long? projectId = null)
    {
        using var operation = AppLog.Begin("Repository.GetContacts", $"projectId={projectId}", "DEBUG");
        try
        {
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT c.Id,c.FullName,c.EmailAddress,c.Phone1,c.Phone2,c.BusinessName,c.Active,
                       p.Id,p.Code || ' · ' || COALESCE(NULLIF(TRIM(p.Name),''),
                           NULLIF(TRIM(p.SuronPartNumber),''),NULLIF(TRIM(customer.Name),''),p.Code)
                FROM Contacts c
                LEFT JOIN ProjectContacts pc ON pc.ContactId=c.Id
                LEFT JOIN Projects p ON p.Id=pc.ProjectId
                LEFT JOIN Customers customer ON customer.Id=p.CustomerId
                WHERE $project IS NULL OR EXISTS (
                    SELECT 1 FROM ProjectContacts scope WHERE scope.ContactId=c.Id AND scope.ProjectId=$project)
                ORDER BY c.Active DESC,c.FullName COLLATE NOCASE,c.Id,p.Code COLLATE NOCASE,p.Id
                """;
            Set(cmd, "$project", projectId);
            using var reader = cmd.ExecuteReader();
            var results = new List<ContactRecord>();
            ContactRecord? current = null;
            while (reader.Read())
            {
                long id = reader.GetInt64(0);
                if (current is null || current.Id != id)
                {
                    current = new ContactRecord
                    {
                        Id = id, FullName = reader.GetString(1), EmailAddress = reader.GetString(2),
                        Phone1 = reader.GetString(3), Phone2 = reader.GetString(4), BusinessName = reader.GetString(5),
                        Active = reader.GetInt64(6) == 1
                    };
                    results.Add(current);
                }
                if (!reader.IsDBNull(7)) current.Projects.Add(new ContactProjectRecord(reader.GetInt64(7), reader.GetString(8)));
            }
            operation.Complete($"contacts={results.Count}");
            return results;
        }
        catch (Exception ex) { operation.Fail(ex); throw; }
    }

    /// <summary>Creates or edits a contact. A new contact and its optional project assignment commit together.</summary>
    public long SaveContact(ContactRecord contact, long? projectId = null)
    {
        ArgumentNullException.ThrowIfNull(contact);
        using var operation = AppLog.Begin("Repository.SaveContact", $"contactId={contact.Id}; projectId={projectId}");
        try
        {
            if (ContactRules.Validate(contact) is string error) throw new ArgumentException(error);
            if (contact.Id < 0 || (projectId.HasValue && (projectId.Value <= 0 || contact.Id != 0)))
                throw new ArgumentException("שיוך אוטומטי אפשרי רק בעת יצירת איש קשר חדש לפרויקט שמור.");
            bool isNew = contact.Id == 0;
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = isNew ? """
                INSERT INTO Contacts(FullName,EmailAddress,Phone1,Phone2,BusinessName,Active)
                VALUES($name,$email,$phone1,$phone2,$business,1)
                """ : """
                UPDATE Contacts SET FullName=$name,EmailAddress=$email,Phone1=$phone1,Phone2=$phone2,BusinessName=$business
                WHERE Id=$id
                """;
            Set(cmd, "$name", contact.FullName.Trim());
            Set(cmd, "$email", contact.EmailAddress?.Trim() ?? "");
            Set(cmd, "$phone1", contact.Phone1?.Trim() ?? "");
            Set(cmd, "$phone2", contact.Phone2?.Trim() ?? "");
            Set(cmd, "$business", contact.BusinessName?.Trim() ?? "");
            if (!isNew) Set(cmd, "$id", contact.Id);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("איש הקשר לא נמצא. יש לרענן את הרשימה.");
            long id = contact.Id;
            if (isNew)
            {
                using var identity = connection.CreateCommand();
                identity.Transaction = tx;
                identity.CommandText = "SELECT last_insert_rowid();";
                id = (long)identity.ExecuteScalar()!;
            }
            WriteActivity(connection, tx, "Contact", id, isNew ? "יצירת איש קשר" : "עדכון איש קשר", $"מזהה איש קשר: {id}");
            if (projectId.HasValue) AssignContactInternal(connection, tx, projectId.Value, id);
            tx.Commit();
            operation.Complete($"contactId={id}; transaction committed");
            return id;
        }
        catch (Exception ex) { operation.Fail(ex); throw; }
    }

    public void SetContactActive(long contactId, bool active)
    {
        using var operation = AppLog.Begin("Repository.SetContactActive", $"contactId={contactId}; active={active}");
        try
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            // Atomic predicate and trigger both guard the transition, including concurrent assignments.
            cmd.CommandText = """
                UPDATE Contacts SET Active=$active WHERE Id=$id
                AND ($active=1 OR NOT EXISTS (SELECT 1 FROM ProjectContacts WHERE ContactId=$id))
                """;
            Set(cmd, "$id", contactId);
            Set(cmd, "$active", active ? 1 : 0);
            if (cmd.ExecuteNonQuery() != 1)
            {
                using var check = connection.CreateCommand();
                check.Transaction = tx;
                check.CommandText = "SELECT COUNT(*) FROM ProjectContacts WHERE ContactId=$id";
                Set(check, "$id", contactId);
                if (!active && (long)check.ExecuteScalar()! > 0)
                    throw new InvalidOperationException("לא ניתן לבטל פעילות של איש קשר המשויך לפרויקטים. יש להסיר את כל השיוכים תחילה.");
                throw new InvalidOperationException("איש הקשר לא נמצא. יש לרענן את הרשימה.");
            }
            WriteActivity(connection, tx, "Contact", contactId, active ? "הפעלת איש קשר" : "ביטול פעילות איש קשר", $"מזהה איש קשר: {contactId}");
            tx.Commit();
            operation.Complete("transaction committed");
        }
        catch (Exception ex) { operation.Fail(ex); throw; }
    }

    public void AssignContact(long projectId, long contactId)
    {
        using var operation = AppLog.Begin("Repository.AssignContact", $"projectId={projectId}; contactId={contactId}");
        try
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            AssignContactInternal(connection, tx, projectId, contactId);
            tx.Commit();
            operation.Complete("transaction committed");
        }
        catch (Exception ex) { operation.Fail(ex); throw; }
    }

    private static void AssignContactInternal(SqliteConnection connection, SqliteTransaction tx, long projectId, long contactId)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO ProjectContacts(ProjectId,ContactId)
            SELECT $project,$contact
            WHERE EXISTS (SELECT 1 FROM Projects WHERE Id=$project)
              AND EXISTS (SELECT 1 FROM Contacts WHERE Id=$contact AND Active=1)
              AND NOT EXISTS (SELECT 1 FROM ProjectContacts WHERE ProjectId=$project AND ContactId=$contact)
            """;
        Set(cmd, "$project", projectId);
        Set(cmd, "$contact", contactId);
        if (cmd.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("לא ניתן לשייך את איש הקשר. ייתכן שהוא אינו פעיל, כבר משויך לפרויקט או שהפרויקט אינו קיים. יש לרענן את הרשימה.");
        WriteActivity(connection, tx, "Project", projectId, "שיוך איש קשר", $"מזהה איש קשר: {contactId}");
    }

    public void RemoveContactAssignment(long projectId, long contactId)
    {
        using var operation = AppLog.Begin("Repository.RemoveContactAssignment", $"projectId={projectId}; contactId={contactId}");
        try
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM ProjectContacts WHERE ProjectId=$project AND ContactId=$contact
                """;
            Set(cmd, "$project", projectId);
            Set(cmd, "$contact", contactId);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("השיוך אינו קיים. יש לרענן את הרשימה.");
            WriteActivity(connection, tx, "Project", projectId, "הסרת שיוך איש קשר", $"מזהה איש קשר: {contactId}");
            tx.Commit();
            operation.Complete("transaction committed");
        }
        catch (Exception ex) { operation.Fail(ex); throw; }
    }
}
