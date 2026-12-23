using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class ProjectOrderDeliveryTests
{
    private static ProjectOrderLineRecord Line(long projectId, double qty = 50, string item = "Part A") =>
        new() { ProjectId = projectId, ItemName = item, OrderedQuantity = qty };

    private static ProjectDeliveryRecord Delivery(long lineId, double qty, string state = DeliveryRules.Delivered) =>
        new()
        {
            OrderLineId = lineId, Quantity = qty, DeliveryDate = new DateTime(2026, 12, 15),
            DeliveryType = "דוגמאות לאישור", DeliveryState = state,
            ApprovalStatus = DeliveryRules.AwaitingApproval
        };

    [TestMethod]
    public void NewSchema_DoesNotModifyLegacyProjectQuantity()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        project.Quantity = 50;
        test.Repository.SaveProject(project);
        test.Repository.Initialize();
        Assert.AreEqual(50.0, test.Repository.GetProjects().Single().Quantity);
        Assert.AreEqual(0, test.Repository.GetProjectOrderLines(project.Id).Count);
    }

    [TestMethod]
    public void MultipleOrderLines_HaveIndependentBalances()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var first = Line(project.Id);
        var second = Line(project.Id, 100, "Part B");
        var third = Line(project.Id, 20, "Part C");
        test.Repository.SaveProjectOrderLine(first);
        test.Repository.SaveProjectOrderLine(second);
        test.Repository.SaveProjectOrderLine(third);
        test.Repository.SaveProjectDelivery(Delivery(first.Id, 5));
        test.Repository.SaveProjectDelivery(Delivery(second.Id, 100));
        test.Repository.SaveProjectDelivery(Delivery(third.Id, 10));

        var lines = test.Repository.GetProjectOrderLines(project.Id);
        Assert.AreEqual(3, lines.Count);
        Assert.AreEqual(1, lines[0].LineNumber);
        Assert.AreEqual(2, lines[1].LineNumber);
        Assert.AreEqual(3, lines[2].LineNumber);
        Assert.AreEqual(45.0, lines[0].RemainingQuantity);
        Assert.AreEqual("10%", lines[0].ProgressText);
        Assert.AreEqual("סופק במלואו", lines[1].QuantityState);
        Assert.AreEqual(10.0, lines[2].RemainingQuantity);
    }

    [TestMethod]
    public void PlannedDelivery_DoesNotReduceDeliveredBalance_ApprovalIsIndependent()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var line = Line(project.Id);
        test.Repository.SaveProjectOrderLine(line);
        var sample = Delivery(line.Id, 5);
        var planned = Delivery(line.Id, 45, DeliveryRules.Planned);
        planned.ApprovalStatus = DeliveryRules.NoApproval;
        test.Repository.SaveProjectDelivery(sample);
        test.Repository.SaveProjectDelivery(planned);

        var loaded = test.Repository.GetProjectOrderLines(project.Id).Single();
        Assert.AreEqual(5.0, loaded.DeliveredQuantity);
        Assert.AreEqual(45.0, loaded.RemainingQuantity);
        Assert.AreEqual(2, test.Repository.GetProjectDeliveries(line.Id).Count);
        Assert.AreEqual(DeliveryRules.AwaitingApproval, test.Repository.GetProjectDeliveries(line.Id)[0].ApprovalStatus);
    }

    [TestMethod]
    public void CannotOverDeliverOrReduceOrderBelowPreviouslySupplied()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var line = Line(project.Id);
        test.Repository.SaveProjectOrderLine(line);
        test.Repository.SaveProjectDelivery(Delivery(line.Id, 5));
        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.SaveProjectDelivery(Delivery(line.Id, 46)));
        line.OrderedQuantity = 4;
        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.SaveProjectOrderLine(line));
        Assert.AreEqual(50.0, test.Repository.GetProjectOrderLines(project.Id).Single().OrderedQuantity);
        Assert.AreEqual(5.0, test.Repository.GetProjectOrderLines(project.Id).Single().DeliveredQuantity);
    }

    [TestMethod]
    public void ReducingOrderToAlreadyDeliveredQuantity_IsAllowed()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var line = Line(project.Id);
        test.Repository.SaveProjectOrderLine(line);
        test.Repository.SaveProjectDelivery(Delivery(line.Id, 5));

        line.OrderedQuantity = 5;
        test.Repository.SaveProjectOrderLine(line);

        var updated = test.Repository.GetProjectOrderLines(project.Id).Single();
        Assert.AreEqual(5.0, updated.OrderedQuantity);
        Assert.AreEqual(5.0, updated.DeliveredQuantity);
        Assert.AreEqual(0.0, updated.RemainingQuantity);
    }

    [TestMethod]
    public void PlannedDelivery_DoesNotPreventReducingOrderQuantity()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var line = Line(project.Id);
        test.Repository.SaveProjectOrderLine(line);
        test.Repository.SaveProjectDelivery(Delivery(line.Id, 45, DeliveryRules.Planned));

        line.OrderedQuantity = 10;
        test.Repository.SaveProjectOrderLine(line);

        var updated = test.Repository.GetProjectOrderLines(project.Id).Single();
        Assert.AreEqual(10.0, updated.OrderedQuantity);
        Assert.AreEqual(0.0, updated.DeliveredQuantity);
        Assert.AreEqual(10.0, updated.RemainingQuantity);
    }

    [TestMethod]
    public void ChangingPlannedToDelivered_UpdatesBalance_AndApprovalDoesNotChangeIt()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var line = Line(project.Id);
        test.Repository.SaveProjectOrderLine(line);
        var delivery = Delivery(line.Id, 5, DeliveryRules.Planned);
        test.Repository.SaveProjectDelivery(delivery);
        Assert.AreEqual(0.0, test.Repository.GetProjectOrderLines(project.Id).Single().DeliveredQuantity);
        delivery.DeliveryState = DeliveryRules.Delivered;
        test.Repository.SaveProjectDelivery(delivery);
        Assert.AreEqual(5.0, test.Repository.GetProjectOrderLines(project.Id).Single().DeliveredQuantity);
        delivery.ApprovalStatus = DeliveryRules.Approved;
        test.Repository.SaveProjectDelivery(delivery);
        Assert.AreEqual(5.0, test.Repository.GetProjectOrderLines(project.Id).Single().DeliveredQuantity);
        Assert.AreEqual(DeliveryRules.Approved, test.Repository.GetProjectDeliveries(line.Id).Single().ApprovalStatus);
    }

    [TestMethod]
    public void RemovingDeliveryRestoresRemaining_ButLineWithHistoryCannotBeRemoved()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var line = Line(project.Id);
        test.Repository.SaveProjectOrderLine(line);
        var delivery = Delivery(line.Id, 5);
        test.Repository.SaveProjectDelivery(delivery);
        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.DeleteProjectOrderLine(project.Id, line.Id));
        test.Repository.DeleteProjectDelivery(line.Id, delivery.Id);
        Assert.AreEqual(50.0, test.Repository.GetProjectOrderLines(project.Id).Single().RemainingQuantity);
        test.Repository.DeleteProjectOrderLine(project.Id, line.Id);
        Assert.AreEqual(0, test.Repository.GetProjectOrderLines(project.Id).Count);
    }

    [TestMethod]
    public void InvalidQuantityOrStatus_DoesNotCreateDelivery()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var line = Line(project.Id);
        test.Repository.SaveProjectOrderLine(line);
        Assert.ThrowsExactly<ArgumentException>(() => test.Repository.SaveProjectDelivery(Delivery(line.Id, 0)));
        Assert.ThrowsExactly<ArgumentException>(() => test.Repository.SaveProjectDelivery(Delivery(line.Id, double.NaN)));
        var invalid = Delivery(line.Id, 5);
        invalid.ApprovalStatus = "unknown";
        Assert.ThrowsExactly<ArgumentException>(() => test.Repository.SaveProjectDelivery(invalid));
        Assert.AreEqual(0, test.Repository.GetProjectDeliveries(line.Id).Count);
    }

    [TestMethod]
    public void DeliveryUpdate_CannotMoveRecordToAnotherOrderLine()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var one = Line(project.Id);
        var two = Line(project.Id, 10, "Other");
        test.Repository.SaveProjectOrderLine(one);
        test.Repository.SaveProjectOrderLine(two);
        var delivery = Delivery(one.Id, 5);
        test.Repository.SaveProjectDelivery(delivery);
        delivery.OrderLineId = two.Id;
        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.SaveProjectDelivery(delivery));
        Assert.AreEqual(5.0, test.Repository.GetProjectOrderLines(project.Id)[0].DeliveredQuantity);
        Assert.AreEqual(0.0, test.Repository.GetProjectOrderLines(project.Id)[1].DeliveredQuantity);
    }
}
