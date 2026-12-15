using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class ProjectRepositoryWorkflowTests
{
    [TestMethod]
    public void Initialize_RequiresExistingDatabaseFile()
    {
        using var test = new TestDatabase(initialize: false);
        Assert.IsFalse(File.Exists(test.DatabasePath));
        Assert.ThrowsExactly<FileNotFoundException>(() => test.Repository.Initialize());
        Assert.IsFalse(File.Exists(test.DatabasePath));
    }

    [TestMethod]
    public void Initialize_CreatesRequiredTablesInExistingDatabase()
    {
        using var test = new TestDatabase();
        test.Repository.Initialize(); // initialization is intentionally idempotent
        Assert.AreEqual(0, test.Repository.GetProjects().Count);
        Assert.AreEqual(0, test.Repository.GetTasks().Count);
        Assert.AreEqual(0, test.Repository.GetContacts().Count);
    }

    [TestMethod]
    public void SaveProject_AssignsIdentifierAndPersistsTheProject()
    {
        using var test = new TestDatabase();
        var project = test.AddProject("New project");
        Assert.IsTrue(project.Id > 0);
        Assert.IsFalse(string.IsNullOrWhiteSpace(project.Code));

        var reloaded = test.Repository.GetProjects().Single();
        Assert.AreEqual(project.Id, reloaded.Id);
        Assert.AreEqual("New project", reloaded.Name);
    }

    [TestMethod]
    public void SaveTask_NormalizesLegacyStatusAndKeepsProjectAssociation()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var task = new TaskRecord { ProjectId = project.Id, Title = "Inspect sample", Status = "בביצוע" };

        test.Repository.SaveTask(task);

        var loaded = test.Repository.GetTasks().Single();
        Assert.AreEqual(project.Id, loaded.ProjectId);
        Assert.AreEqual("Inspect sample", loaded.Title);
        Assert.AreEqual(TrackingRules.TaskInProgress, loaded.Status);
    }

    [TestMethod]
    public void SaveTask_RejectsMissingTitleWithoutCreatingRow()
    {
        using var test = new TestDatabase();
        Assert.ThrowsExactly<ArgumentException>(() => test.Repository.SaveTask(new TaskRecord { Title = "  " }));
        Assert.AreEqual(0, test.Repository.GetTasks().Count);
    }

    [TestMethod]
    public void ProjectHierarchy_CanAssignAndDetachAnExistingChild()
    {
        using var test = new TestDatabase();
        var master = test.AddProject("Master");
        var child = test.AddProject("Child");
        test.Repository.SetMasterProject(master.Id, true);
        test.Repository.AssignChildProject(master.Id, child.Id);

        var children = test.Repository.GetProjects();
        Assert.IsTrue(children.Single(p => p.Id == master.Id).IsMaster);
        Assert.AreEqual(master.Id, children.Single(p => p.Id == child.Id).MasterProjectId);

        test.Repository.DetachChildProject(master.Id, child.Id);
        Assert.IsNull(test.Repository.GetProjects().Single(p => p.Id == child.Id).MasterProjectId);
        test.Repository.SetMasterProject(master.Id, false);
        Assert.IsFalse(test.Repository.GetProjects().Single(p => p.Id == master.Id).IsMaster);
    }

    [TestMethod]
    public void Contacts_SameContactMayBeAssignedToMultipleProjects()
    {
        using var test = new TestDatabase();
        var first = test.AddProject("First");
        var second = test.AddProject("Second");
        var id = test.Repository.SaveContact(new ContactRecord
        {
            FullName = "Alice Example",
            EmailAddress = "alice@example.com"
        });
        test.Repository.AssignContact(first.Id, id);
        test.Repository.AssignContact(second.Id, id);

        Assert.AreEqual(2, test.Repository.GetContacts().Single().Projects.Count);
        Assert.AreEqual(id, test.Repository.GetContacts(first.Id).Single().Id);
        Assert.AreEqual(id, test.Repository.GetContacts(second.Id).Single().Id);
    }

    [TestMethod]
    public void Contacts_AssignedContactCannotBeDeactivated()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var id = test.Repository.SaveContact(new ContactRecord { FullName = "Bob Example" });
        test.Repository.AssignContact(project.Id, id);

        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.SetContactActive(id, false));
        Assert.IsTrue(test.Repository.GetContacts().Single().Active);

        test.Repository.RemoveContactAssignment(project.Id, id);
        test.Repository.SetContactActive(id, false);
        Assert.IsFalse(test.Repository.GetContacts().Single().Active);
    }

    [TestMethod]
    public void Contacts_FailedAutomaticAssignmentRollsBackCreation()
    {
        using var test = new TestDatabase();

        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.SaveContact(
            new ContactRecord { FullName = "Should not persist" }, long.MaxValue));

        Assert.AreEqual(0, test.Repository.GetContacts().Count);
    }
}
