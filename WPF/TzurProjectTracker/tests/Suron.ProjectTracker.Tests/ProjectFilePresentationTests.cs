using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Views;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class ProjectFilePresentationTests
{
    [TestMethod]
    public void GetFileName_LocalFile_ReturnsNameAndExtension()
    {
        Assert.AreEqual("Report 2026.pdf", ProjectFileLinkPresentation.GetFileName(@"C:\Projects\Report 2026.pdf"));
    }

    [TestMethod]
    public void GetFileName_UncFile_ReturnsLeafName()
    {
        Assert.AreEqual("drawing.sldprt", ProjectFileLinkPresentation.GetFileName(@"\\server\share\drawing.sldprt"));
    }

    [TestMethod]
    public void GetFileName_HttpFile_DecodesNameAndIgnoresQuery()
    {
        Assert.AreEqual("Final Report.pdf", ProjectFileLinkPresentation.GetFileName(
            "https://example.org/reports/Final%20Report.pdf?download=1#page=2"));
    }

    [TestMethod]
    public void GetFileName_WebsiteRoot_ReturnsHost()
    {
        Assert.AreEqual("example.org", ProjectFileLinkPresentation.GetFileName("https://example.org/"));
    }

    [TestMethod]
    public void GetFileName_EmptyInput_ReturnsEmptyString()
    {
        Assert.AreEqual(string.Empty, ProjectFileLinkPresentation.GetFileName(null));
        Assert.AreEqual(string.Empty, ProjectFileLinkPresentation.GetFileName("  "));
    }
}
