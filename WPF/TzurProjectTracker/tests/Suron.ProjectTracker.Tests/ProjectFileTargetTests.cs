using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Infrastructure;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class ProjectFileTargetTests
{
    [TestMethod]
    public void TryNormalize_AbsoluteWindowsPath_PreservesFilePathWithoutFileAccess()
    {
        const string path = @"C:\Reports\Missing #1%20.pdf";

        var valid = ProjectFileTarget.TryNormalize(path, out var normalized);

        Assert.IsTrue(valid);
        Assert.AreEqual(path, normalized);
    }

    [TestMethod]
    public void TryNormalize_ForwardSlashes_ConvertsToWindowsSeparators()
    {
        Assert.IsTrue(ProjectFileTarget.TryNormalize("C:/Reports/example.pdf", out var normalized));
        Assert.AreEqual(@"C:\Reports\example.pdf", normalized);
    }

    [TestMethod]
    public void TryNormalize_UncPath_IsAccepted()
    {
        const string path = @"\\fileserver\projects\archive\report.pdf";

        Assert.IsTrue(ProjectFileTarget.TryNormalize(path, out var normalized));
        Assert.AreEqual(path, normalized);
    }

    [TestMethod]
    public void TryNormalize_HttpsLink_RetainsOriginalLink()
    {
        const string link = "https://example.org/docs/report.pdf?download=1#section";

        Assert.IsTrue(ProjectFileTarget.TryNormalize(link, out var normalized));
        Assert.AreEqual(link, normalized);
    }

    [TestMethod]
    public void TryNormalize_InvalidInputs_AreRejected()
    {
        string?[] invalidInputs =
        {
            null, "", "   ", "report.pdf", @"reports\report.pdf", @".\report.pdf",
            @"C:\", @"\\server\share\", @"\\?\C:\folder\file.txt", @"\\.\C:\file.txt",
            @"C:\folder\report:extra.pdf", @"C:\folder\*.pdf", "ftp://example.org/report.pdf",
            "javascript:alert(1)", "C:\\folder\\file\nname.pdf"
        };

        foreach (var input in invalidInputs)
        {
            Assert.IsFalse(ProjectFileTarget.TryNormalize(input, out var result), $"Unexpectedly accepted: {input}");
            Assert.AreEqual(string.Empty, result);
        }
    }

    [TestMethod]
    public void TryNormalize_LeadingAndTrailingWhitespace_IsTrimmed()
    {
        Assert.IsTrue(ProjectFileTarget.TryNormalize("  C:\\Reports\\final.pdf  ", out var normalized));
        Assert.AreEqual(@"C:\Reports\final.pdf", normalized);
    }
}
