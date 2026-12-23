using System.Globalization;
using Microsoft.Data.Sqlite;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Data;

public sealed partial class ProjectRepository
{
    private const string OrderSchema = """
        CREATE TABLE IF NOT EXISTS ProjectOrderLines (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ProjectId INTEGER NOT NULL REFERENCES Projects(Id) ON DELETE CASCADE,
            LineNumber INTEGER NOT NULL CHECK (LineNumber > 0),
            ItemName TEXT NOT NULL CHECK(length(trim(ItemName)) > 0),
            OrderedQuantity REAL NOT NULL CHECK (OrderedQuantity > 0),
            CreatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            UpdatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            UNIQUE(ProjectId,LineNumber)
        );
        CREATE INDEX IF NOT EXISTS IX_ProjectOrderLines_Project ON ProjectOrderLines(ProjectId,LineNumber);
        CREATE TABLE IF NOT EXISTS ProjectDeliveries (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            OrderLineId INTEGER NOT NULL REFERENCES ProjectOrderLines(Id) ON DELETE RESTRICT,
            DeliveryDate TEXT NOT NULL,
            Quantity REAL NOT NULL CHECK(Quantity > 0),
            DeliveryType TEXT NOT NULL,
            DeliveryState TEXT NOT NULL CHECK(DeliveryState IN ('מתוכנן','סופק')),
            ApprovalStatus TEXT NOT NULL CHECK(ApprovalStatus IN ('לא נדרש','ממתין לאישור','אושר','נדחה')),
            CreatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            UpdatedAtUtc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))
        );
        CREATE INDEX IF NOT EXISTS IX_ProjectDeliveries_Line_Date ON ProjectDeliveries(OrderLineId,DeliveryDate,Id);
        """;

    // Called by Initialize after the legacy schema. Existing Projects.Quantity stays unchanged.
    private static void InitializeOrderSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = OrderSchema;
        command.ExecuteNonQuery();
    }

    public List<ProjectOrderLineRecord> GetProjectOrderLines(long projectId)
    {
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT l.Id,l.ProjectId,l.LineNumber,l.ItemName,l.OrderedQuantity,
                   COALESCE(SUM(CASE WHEN d.DeliveryState='סופק' THEN d.Quantity ELSE 0 END),0)
            FROM ProjectOrderLines l
            LEFT JOIN ProjectDeliveries d ON d.OrderLineId=l.Id
            WHERE l.ProjectId=$project
            GROUP BY l.Id,l.ProjectId,l.LineNumber,l.ItemName,l.OrderedQuantity
            ORDER BY l.LineNumber
            """;
        Set(cmd, "$project", projectId);
        var result = new List<ProjectOrderLineRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) result.Add(new ProjectOrderLineRecord
        {
            Id = reader.GetInt64(0), ProjectId = reader.GetInt64(1),
            LineNumber = reader.GetInt32(2), ItemName = reader.GetString(3),
            OrderedQuantity = reader.GetDouble(4), DeliveredQuantity = reader.GetDouble(5)
        });
        return result;
    }

    public List<ProjectDeliveryRecord> GetProjectDeliveries(long orderLineId)
    {
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT Id,OrderLineId,DeliveryDate,Quantity,DeliveryType,DeliveryState,ApprovalStatus
            FROM ProjectDeliveries WHERE OrderLineId=$id ORDER BY DeliveryDate,Id
            """;
        Set(cmd, "$id", orderLineId);
        var result = new List<ProjectDeliveryRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) result.Add(new ProjectDeliveryRecord
        {
            Id = reader.GetInt64(0), OrderLineId = reader.GetInt64(1),
            DeliveryDate = DateTime.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
            Quantity = reader.GetDouble(3), DeliveryType = reader.GetString(4),
            DeliveryState = reader.GetString(5), ApprovalStatus = reader.GetString(6)
        });
        return result;
    }

    public long SaveProjectOrderLine(ProjectOrderLineRecord line)
    {
        if (line.ProjectId <= 0) throw new ArgumentException("יש לשמור את הפרויקט לפני יצירת שורות הזמנה.");
        if (string.IsNullOrWhiteSpace(line.ItemName)) throw new ArgumentException("יש להזין שם פריט.");
        if (!DeliveryRules.IsValidQuantity(line.OrderedQuantity))
            throw new ArgumentException("כמות מוזמנת חייבת להיות מספר חיובי.");

        using var operation = AppLog.Begin("Repository.SaveProjectOrderLine", $"projectId={line.ProjectId}; lineId={line.Id}");
        try
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            if (line.Id == 0)
            {
                using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO ProjectOrderLines(ProjectId,LineNumber,ItemName,OrderedQuantity)
                    SELECT $project,COALESCE(MAX(LineNumber),0)+1,$name,$quantity
                    FROM ProjectOrderLines WHERE ProjectId=$project
                    """;
                Set(cmd, "$project", line.ProjectId);
                Set(cmd, "$name", line.ItemName.Trim());
                Set(cmd, "$quantity", line.OrderedQuantity);
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("לא ניתן להוסיף שורת הזמנה.");
                line.Id = LastInsertedId(connection, tx);
            }
            else
            {
                using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE ProjectOrderLines
                    SET ItemName=$name,OrderedQuantity=$quantity,
                        UpdatedAtUtc=strftime('%Y-%m-%dT%H:%M:%fZ','now')
                    WHERE Id=$id AND ProjectId=$project AND $quantity+0.000000001 >=
                        (SELECT COALESCE(SUM(Quantity),0) FROM ProjectDeliveries
                         WHERE OrderLineId=$id AND DeliveryState='סופק')
                    """;
                Set(cmd, "$id", line.Id);
                Set(cmd, "$project", line.ProjectId);
                Set(cmd, "$name", line.ItemName.Trim());
                Set(cmd, "$quantity", line.OrderedQuantity);
                if (cmd.ExecuteNonQuery() != 1)
                    throw new InvalidOperationException("השורה לא נמצאה או שהכמות קטנה מכמות שכבר סופקה.");
            }
            WriteActivity(connection, tx, "Project", line.ProjectId, "עדכון שורת הזמנה", line.ItemName.Trim());
            tx.Commit();
            operation.Complete("order line saved");
            return line.Id;
        }
        catch (Exception ex) { operation.Fail(ex); throw; }
    }

    public void DeleteProjectOrderLine(long projectId, long orderLineId)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DELETE FROM ProjectOrderLines WHERE Id=$id AND ProjectId=$project
            AND NOT EXISTS(SELECT 1 FROM ProjectDeliveries WHERE OrderLineId=$id)
            """;
        Set(cmd, "$id", orderLineId);
        Set(cmd, "$project", projectId);
        if (cmd.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("אפשר למחוק רק שורת הזמנה ללא היסטוריית אספקות.");
        WriteActivity(connection, tx, "Project", projectId, "מחיקת שורת הזמנה", $"שורה {orderLineId}");
        tx.Commit();
    }

    public long SaveProjectDelivery(ProjectDeliveryRecord delivery)
    {
        if (delivery.OrderLineId <= 0) throw new ArgumentException("יש לבחור שורת הזמנה.");
        if (!DeliveryRules.IsValidQuantity(delivery.Quantity))
            throw new ArgumentException("כמות אספקה חייבת להיות מספר חיובי.");
        if (delivery.DeliveryDate == default) throw new ArgumentException("יש לבחור תאריך אספקה.");
        if (!DeliveryRules.States.Contains(delivery.DeliveryState) ||
            !DeliveryRules.Approvals.Contains(delivery.ApprovalStatus) ||
            string.IsNullOrWhiteSpace(delivery.DeliveryType))
            throw new ArgumentException("סוג האספקה או הסטטוס אינם תקינים.");

        using var operation = AppLog.Begin("Repository.SaveProjectDelivery", $"lineId={delivery.OrderLineId}; deliveryId={delivery.Id}");
        try
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            long projectId;
            double ordered;
            using (var line = connection.CreateCommand())
            {
                line.Transaction = tx;
                line.CommandText = "SELECT ProjectId,OrderedQuantity FROM ProjectOrderLines WHERE Id=$id";
                Set(line, "$id", delivery.OrderLineId);
                using var reader = line.ExecuteReader();
                if (!reader.Read()) throw new InvalidOperationException("שורת ההזמנה לא קיימת.");
                projectId = reader.GetInt64(0);
                ordered = reader.GetDouble(1);
            }
            double deliveredSoFar;
            using (var sum = connection.CreateCommand())
            {
                sum.Transaction = tx;
                sum.CommandText = """
                    SELECT COALESCE(SUM(Quantity),0) FROM ProjectDeliveries
                    WHERE OrderLineId=$line AND DeliveryState='סופק' AND Id<>$excluded
                    """;
                Set(sum, "$line", delivery.OrderLineId);
                Set(sum, "$excluded", delivery.Id);
                deliveredSoFar = Convert.ToDouble(sum.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            if (delivery.DeliveryState == DeliveryRules.Delivered &&
                deliveredSoFar + delivery.Quantity > ordered + 0.000000001)
                throw new InvalidOperationException("הכמות שסופקה חורגת מהכמות המוזמנת בשורה.");
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = delivery.Id == 0 ? """
                INSERT INTO ProjectDeliveries(OrderLineId,DeliveryDate,Quantity,DeliveryType,DeliveryState,ApprovalStatus)
                VALUES($line,$date,$quantity,$type,$state,$approval)
                """ : """
                UPDATE ProjectDeliveries SET DeliveryDate=$date,Quantity=$quantity,
                  DeliveryType=$type,DeliveryState=$state,ApprovalStatus=$approval,
                  UpdatedAtUtc=strftime('%Y-%m-%dT%H:%M:%fZ','now')
                WHERE Id=$id AND OrderLineId=$line
                """;
            Set(cmd, "$line", delivery.OrderLineId);
            Set(cmd, "$date", delivery.DeliveryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            Set(cmd, "$quantity", delivery.Quantity);
            Set(cmd, "$type", delivery.DeliveryType.Trim());
            Set(cmd, "$state", delivery.DeliveryState);
            Set(cmd, "$approval", delivery.ApprovalStatus);
            if (delivery.Id != 0) Set(cmd, "$id", delivery.Id);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("אספקה לא נמצאה או לא נשמרה.");
            if (delivery.Id == 0) delivery.Id = LastInsertedId(connection, tx);
            WriteActivity(connection, tx, "Project", projectId, "עדכון אספקה",
                $"שורה {delivery.OrderLineId}, כמות {delivery.Quantity.ToString(CultureInfo.InvariantCulture)}, מצב {delivery.DeliveryState}");
            tx.Commit();
            operation.Complete("delivery saved");
            return delivery.Id;
        }
        catch (Exception ex) { operation.Fail(ex); throw; }
    }

    public void DeleteProjectDelivery(long orderLineId, long deliveryId)
    {
        using var connection = Open();
        using var tx = connection.BeginTransaction();
        long projectId;
        using (var get = connection.CreateCommand())
        {
            get.Transaction = tx;
            get.CommandText = "SELECT ProjectId FROM ProjectOrderLines WHERE Id=$line";
            Set(get, "$line", orderLineId);
            projectId = Convert.ToInt64(get.ExecuteScalar() ??
                throw new InvalidOperationException("שורת הזמנה לא נמצאה."), CultureInfo.InvariantCulture);
        }
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM ProjectDeliveries WHERE Id=$id AND OrderLineId=$line";
        Set(cmd, "$id", deliveryId);
        Set(cmd, "$line", orderLineId);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("אספקה לא נמצאה.");
        WriteActivity(connection, tx, "Project", projectId, "מחיקת אספקה", $"אספקה {deliveryId}");
        tx.Commit();
    }
}
