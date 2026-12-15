using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class TrackingRulesTests
{
    private static readonly DateTime Today = new DateTime(2026, 12, 15);

    [TestMethod]
    public void ProjectFollowUp_RespectsInactiveAndCompletedProjects()
    {
        Assert.AreEqual("לא פעיל", TrackingRules.GetProjectFollowUpStatus(
            new ProjectRecord { IsActive = false, FollowUpDate = Today.AddDays(-10) }, Today));
        Assert.AreEqual("נסגר", TrackingRules.GetProjectFollowUpStatus(
            new ProjectRecord { Status = TrackingRules.Completed, FollowUpDate = Today.AddDays(-10) }, Today));
    }

    [TestMethod]
    public void ProjectFollowUp_UsesCorrectDateThresholds()
    {
        var project = new ProjectRecord();
        Assert.AreEqual("חסר תאריך מעקב", TrackingRules.GetProjectFollowUpStatus(project, Today));
        project.FollowUpDate = Today.AddDays(-1);
        Assert.AreEqual("באיחור", TrackingRules.GetProjectFollowUpStatus(project, Today));
        project.FollowUpDate = Today;
        Assert.AreEqual("היום", TrackingRules.GetProjectFollowUpStatus(project, Today));
        project.FollowUpDate = Today.AddDays(3);
        Assert.AreEqual("בקרוב", TrackingRules.GetProjectFollowUpStatus(project, Today));
        project.FollowUpDate = Today.AddDays(4);
        Assert.AreEqual("תקין", TrackingRules.GetProjectFollowUpStatus(project, Today));
    }

    [TestMethod]
    public void DeliveryStatus_UsesSevenDayWindow()
    {
        var project = new ProjectRecord();
        Assert.AreEqual("חסר תאריך אספקה", TrackingRules.GetDeliveryStatus(project, Today));
        project.DeliveryDate = Today.AddDays(-1);
        Assert.AreEqual("אספקה באיחור", TrackingRules.GetDeliveryStatus(project, Today));
        project.DeliveryDate = Today.AddDays(7);
        Assert.AreEqual("אספקה ב-7 ימים", TrackingRules.GetDeliveryStatus(project, Today));
        project.DeliveryDate = Today.AddDays(8);
        Assert.AreEqual("תקין", TrackingRules.GetDeliveryStatus(project, Today));
        project.IsActive = false;
        Assert.AreEqual("לא רלוונטי", TrackingRules.GetDeliveryStatus(project, Today));
    }

    [TestMethod]
    public void TaskStatusNormalization_MapsLegacyStatuses()
    {
        Assert.AreEqual(TrackingRules.TaskStarted, TrackingRules.NormalizeTaskStatus("פתוח"));
        Assert.AreEqual(TrackingRules.TaskInTreatment, TrackingRules.NormalizeTaskStatus("ממתין"));
        Assert.AreEqual(TrackingRules.TaskInProgress, TrackingRules.NormalizeTaskStatus("בביצוע"));
        Assert.AreEqual(TrackingRules.TaskFinished, TrackingRules.NormalizeTaskStatus(TrackingRules.Completed));
        Assert.AreEqual("custom status", TrackingRules.NormalizeTaskStatus("custom status"));
    }

    [TestMethod]
    public void TaskDeadline_CompletedTaskIsNeverOverdue()
    {
        var task = new TaskRecord { Status = TrackingRules.TaskFinished, DueDate = Today.AddMonths(-1) };
        Assert.AreEqual("נסגר", TrackingRules.GetTaskDeadlineStatus(task, Today));
    }

    [TestMethod]
    public void TaskDeadline_OpenTaskCanBeOverdue()
    {
        var task = new TaskRecord { Status = TrackingRules.TaskInProgress, DueDate = Today.AddDays(-1) };
        Assert.AreEqual("באיחור", TrackingRules.GetTaskDeadlineStatus(task, Today));
    }
}
