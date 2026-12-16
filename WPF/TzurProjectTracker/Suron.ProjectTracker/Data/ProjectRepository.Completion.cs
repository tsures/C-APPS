using Microsoft.Data.Sqlite;
using Suron.ProjectTracker.Models;
using Suron.ProjectTracker.Infrastructure;

namespace Suron.ProjectTracker.Data;

public sealed partial class ProjectRepository
{
    public void SetProjectCompleted(long projectId, bool completed) =>
        SetCompletedStatus("Projects", "Project", projectId, completed,
            TrackingRules.Completed, "חדש");

    public void SetTaskCompleted(long taskId, bool completed) =>
        SetCompletedStatus("Tasks", "Task", taskId, completed,
            TrackingRules.TaskFinished, TrackingRules.TaskStarted);

    private void SetCompletedStatus(string table, string entityType, long id,
        bool completed, string finishedStatus, string reopenedStatus)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        // SQL identifiers are fixed by the two public entry points, never user input.
        if (table != "Projects" && table != "Tasks")
            throw new ArgumentException("Unsupported entity type", nameof(table));

        using var operation = AppLog.Begin("Repository.SetCompletedStatus",
            $"entity={entityType}; id={id}; completed={completed}");
        try
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            using var read = connection.CreateCommand();
            read.Transaction = tx;
            read.CommandText = $"SELECT Status FROM {table} WHERE Id=$id";
            Set(read, "$id", id);
            var oldStatus = read.ExecuteScalar() as string
                ?? throw new InvalidOperationException("הרשומה אינה קיימת. יש לרענן את הרשימה.");
            bool alreadyCompleted = table == "Projects"
                ? oldStatus == finishedStatus
                : TrackingRules.IsTaskCompleted(oldStatus);
            if (alreadyCompleted == completed)
            {
                tx.Commit();
                operation.Complete("already in requested state");
                return;
            }
            var newStatus = completed ? finishedStatus : reopenedStatus;
            using var update = connection.CreateCommand();
            update.Transaction = tx;
            update.CommandText = $"UPDATE {table} SET Status=$status, UpdatedAtUtc=strftime('%Y-%m-%dT%H:%M:%fZ','now') WHERE Id=$id AND Status=$old";
            Set(update, "$status", newStatus);
            Set(update, "$id", id);
            Set(update, "$old", oldStatus);
            if (update.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("הסטטוס השתנה במקביל. יש לרענן את הרשימה.");
            WriteActivity(connection, tx, entityType, id, "שינוי סטטוס",
                $"{oldStatus} ← {newStatus} (סימון מהיר)");
            tx.Commit();
            operation.Complete("status committed");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }
}
