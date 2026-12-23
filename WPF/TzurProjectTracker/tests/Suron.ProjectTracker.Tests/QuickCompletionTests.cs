using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class QuickCompletionTests
{
    [TestMethod]
    public void SetProjectCompleted_UpdatesOnlyStatusAndWritesAudit()
    {
        using var test = new TestDatabase();
        var project = test.AddProject("Demo");
        project.CustomerOrderNumber = "PO-2026-42";
        project.Quantity = 50;
        project.Status = "בייצור";
        test.Repository.SaveProject(project);

        test.Repository.SetProjectCompleted(project.Id, true);
        var loaded = test.Repository.GetProjects().Single();
        Assert.IsTrue(loaded.IsCompleted);
        Assert.AreEqual(TrackingRules.Completed, loaded.Status);
        Assert.AreEqual("PO-2026-42", loaded.CustomerOrderNumber);
        Assert.AreEqual(50.0, loaded.Quantity);
        Assert.IsTrue(test.Repository.GetActivity().Any(x => x.EntityId == project.Id &&
            x.EntityType == "Project" && x.Action == "שינוי סטטוס"));

        test.Repository.SetProjectCompleted(project.Id, false);
        Assert.AreEqual("חדש", test.Repository.GetProjects().Single().Status);
    }

    [TestMethod]
    public void SetTaskCompleted_UsesExistingWorkflowAndRestoresStart()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var task = new TaskRecord { Title = "Send samples", ProjectId = project.Id, Status = TrackingRules.TaskInProgress };
        test.Repository.SaveTask(task);

        test.Repository.SetTaskCompleted(task.Id, true);
        var completed = test.Repository.GetTasks().Single();
        Assert.IsTrue(completed.IsCompleted);
        Assert.AreEqual(TrackingRules.TaskFinished, completed.Status);
        Assert.AreEqual(project.Id, completed.ProjectId);

        test.Repository.SetTaskCompleted(task.Id, false);
        Assert.AreEqual(TrackingRules.TaskStarted, test.Repository.GetTasks().Single().Status);
    }

    [TestMethod]
    public void SetCompletion_IsIdempotent_NoDuplicateActivityForSameState()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        test.Repository.SetProjectCompleted(project.Id, true);
        int first = test.Repository.GetActivity().Count;
        test.Repository.SetProjectCompleted(project.Id, true);
        Assert.AreEqual(first, test.Repository.GetActivity().Count);
    }

    [TestMethod]
    public void SetCompletion_UnknownIdFailsWithoutCreatingRows()
    {
        using var test = new TestDatabase();
        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.SetProjectCompleted(long.MaxValue, true));
        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.SetTaskCompleted(long.MaxValue, true));
        Assert.AreEqual(0, test.Repository.GetProjects().Count);
        Assert.AreEqual(0, test.Repository.GetTasks().Count);
    }

    [TestMethod]
    public void ProjectStatus_AndTaskStatus_ExposeCompletionThroughExistingStatusField()
    {
        Assert.IsTrue(new ProjectRecord { Status = TrackingRules.Completed }.IsCompleted);
        Assert.IsFalse(new ProjectRecord { Status = "בייצור" }.IsCompleted);
        Assert.IsTrue(new TaskRecord { Status = "הושלם / נסגר" }.IsCompleted);
        Assert.IsFalse(new TaskRecord { Status = TrackingRules.TaskStarted }.IsCompleted);
    }
}
