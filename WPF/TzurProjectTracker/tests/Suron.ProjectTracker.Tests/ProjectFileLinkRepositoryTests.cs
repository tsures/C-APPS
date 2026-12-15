using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class ProjectFileLinkRepositoryTests
{
    [TestMethod]
    public void SaveLink_PersistsOnlyThePath_WithoutCreatingOrCopyingAFile()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var originalPath = Path.Combine(test.DirectoryPath, "source folder", "not-created.pdf");

        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord
        {
            ProjectId = project.Id,
            Target = originalPath,
            Description = "  Specification  "
        });

        var link = test.Repository.GetProjectFileLinks(project.Id).Single();
        Assert.AreEqual(originalPath, link.Target);
        Assert.AreEqual("Specification", link.Description);
        Assert.IsTrue(link.Id > 0);
        Assert.IsFalse(File.Exists(originalPath), "Saving a file reference must not create the source file.");
        Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(originalPath)), "No destination directory should be created.");
    }

    [TestMethod]
    public void SaveLink_AllowsMultipleReferencesAndPreservesInsertionOrder()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();

        string[] paths =
        {
            Path.Combine(test.DirectoryPath, "first.pdf"),
            Path.Combine(test.DirectoryPath, "second.xlsx"),
            Path.Combine(test.DirectoryPath, "third.sldprt")
        };
        foreach (var path in paths)
            test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord { ProjectId = project.Id, Target = path });

        var links = test.Repository.GetProjectFileLinks(project.Id);
        Assert.AreEqual(paths.Length, links.Count);
        for (var i = 0; i < paths.Length; i++) Assert.AreEqual(paths[i], links[i].Target);
    }

    [TestMethod]
    public void GetLinks_OnlyReturnsLinksForRequestedProject()
    {
        using var test = new TestDatabase();
        var first = test.AddProject("First");
        var second = test.AddProject("Second");
        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord
        {
            ProjectId = first.Id,
            Target = Path.Combine(test.DirectoryPath, "first.pdf")
        });
        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord
        {
            ProjectId = second.Id,
            Target = Path.Combine(test.DirectoryPath, "second.pdf")
        });

        Assert.AreEqual("first.pdf", Path.GetFileName(test.Repository.GetProjectFileLinks(first.Id).Single().Target));
        Assert.AreEqual("second.pdf", Path.GetFileName(test.Repository.GetProjectFileLinks(second.Id).Single().Target));
    }

    [TestMethod]
    public void UpdateLink_ChangesReferenceWithoutCreatingAnotherRow()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var oldPath = Path.Combine(test.DirectoryPath, "old.docx");
        var newPath = Path.Combine(test.DirectoryPath, "new.docx");
        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord { ProjectId = project.Id, Target = oldPath });
        var link = test.Repository.GetProjectFileLinks(project.Id).Single();
        var id = link.Id;

        link.Target = newPath;
        link.Description = "Updated";
        test.Repository.SaveProjectFileLink(link);

        var updated = test.Repository.GetProjectFileLinks(project.Id).Single();
        Assert.AreEqual(id, updated.Id);
        Assert.AreEqual(newPath, updated.Target);
        Assert.AreEqual("Updated", updated.Description);
    }

    [TestMethod]
    public void DeleteLink_DoesNotDeleteOrModifyOriginalFile()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        var originalFile = Path.Combine(test.DirectoryPath, "important.pdf");
        File.WriteAllText(originalFile, "original-content");
        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord { ProjectId = project.Id, Target = originalFile });
        var link = test.Repository.GetProjectFileLinks(project.Id).Single();

        test.Repository.DeleteProjectFileLink(project.Id, link.Id);

        Assert.AreEqual(0, test.Repository.GetProjectFileLinks(project.Id).Count);
        Assert.IsTrue(File.Exists(originalFile));
        Assert.AreEqual("original-content", File.ReadAllText(originalFile));
    }

    [TestMethod]
    public void SaveLink_InvalidProjectOrPath_DoesNotPersistAnyReference()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();

        Assert.ThrowsExactly<ArgumentException>(() => test.Repository.SaveProjectFileLink(
            new ProjectFileLinkRecord { ProjectId = 0, Target = @"C:\report.pdf" }));
        Assert.ThrowsExactly<ArgumentException>(() => test.Repository.SaveProjectFileLink(
            new ProjectFileLinkRecord { ProjectId = project.Id, Target = "relative.pdf" }));
        Assert.AreEqual(0, test.Repository.GetProjectFileLinks(project.Id).Count);
    }

    [TestMethod]
    public void UpdateLink_InDifferentProject_IsRejectedAndOriginalIsPreserved()
    {
        using var test = new TestDatabase();
        var first = test.AddProject("First");
        var second = test.AddProject("Second");
        var originalPath = Path.Combine(test.DirectoryPath, "first.pdf");
        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord { ProjectId = first.Id, Target = originalPath });
        var firstLink = test.Repository.GetProjectFileLinks(first.Id).Single();

        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.SaveProjectFileLink(
            new ProjectFileLinkRecord
            {
                Id = firstLink.Id,
                ProjectId = second.Id,
                Target = Path.Combine(test.DirectoryPath, "replacement.pdf")
            }));
        Assert.AreEqual(originalPath, test.Repository.GetProjectFileLinks(first.Id).Single().Target);
        Assert.AreEqual(0, test.Repository.GetProjectFileLinks(second.Id).Count);
    }

    [TestMethod]
    public void DeleteLink_InDifferentProject_IsRejectedAndOriginalIsPreserved()
    {
        using var test = new TestDatabase();
        var first = test.AddProject("First");
        var second = test.AddProject("Second");
        var sourcePath = Path.Combine(test.DirectoryPath, "source.pdf");
        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord { ProjectId = first.Id, Target = sourcePath });
        var firstLink = test.Repository.GetProjectFileLinks(first.Id).Single();

        Assert.ThrowsExactly<InvalidOperationException>(() => test.Repository.DeleteProjectFileLink(second.Id, firstLink.Id));
        Assert.AreEqual(firstLink.Id, test.Repository.GetProjectFileLinks(first.Id).Single().Id);
    }

    [TestMethod]
    public void SaveLink_HttpsUrl_IsStoredUnchanged()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        const string url = "https://example.org/shared/document.pdf?version=1";
        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord { ProjectId = project.Id, Target = url });
        Assert.AreEqual(url, test.Repository.GetProjectFileLinks(project.Id).Single().Target);
    }

    [TestMethod]
    public void SaveAndRemoveLink_AreRecordedInAuditLog()
    {
        using var test = new TestDatabase();
        var project = test.AddProject();
        test.Repository.SaveProjectFileLink(new ProjectFileLinkRecord
        {
            ProjectId = project.Id,
            Target = Path.Combine(test.DirectoryPath, "document.pdf")
        });
        var link = test.Repository.GetProjectFileLinks(project.Id).Single();
        test.Repository.DeleteProjectFileLink(project.Id, link.Id);

        var projectActivity = test.Repository.GetActivity().Where(a => a.EntityType == "Project" && a.EntityId == project.Id).ToList();
        Assert.IsTrue(projectActivity.Any(a => a.Action == "הוספת קישור לקובץ"));
        Assert.IsTrue(projectActivity.Any(a => a.Action == "מחיקת קישור לקובץ"));
    }
}
