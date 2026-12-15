using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Suron.ProjectTracker.Tests;

/// <summary>
/// Checks the Files tab's declarative XAML bindings. This does not replace a running WPF UI test.
/// </summary>
[TestClass]
public sealed class ProjectFilesViewMarkupTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XElement LoadGrid()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ProjectEditorWindow.xaml");
        var root = XDocument.Load(file);
        return root.Descendants(Wpf + "DataGrid").Single(x =>
            (string?)x.Attribute(Xaml + "Name") == "ProjectFileLinksGrid");
    }

    [TestMethod]
    public void FilesGrid_DisplaysNameInsteadOfFullPath()
    {
        var column = LoadGrid().Descendants(Wpf + "DataGridTemplateColumn")
            .Single(x => (string?)x.Attribute("Header") == "שם הקובץ");
        var label = column.Descendants(Wpf + "TextBlock").Single();

        StringAssert.Contains((string?)label.Attribute("Text") ?? "", "ProjectFileLinkNameConverter");
        Assert.AreEqual("{Binding Target}", (string?)label.Attribute("ToolTip"));
    }

    [TestMethod]
    public void FilesGrid_ContainsFileTypeIconBoundToTarget()
    {
        var column = LoadGrid().Descendants(Wpf + "DataGridTemplateColumn")
            .Single(x => (string?)x.Attribute("Header") == "סוג");
        var icon = column.Descendants(Wpf + "Image").Single();

        StringAssert.Contains((string?)icon.Attribute("Source") ?? "", "ProjectFileLinkIconConverter");
    }

    [TestMethod]
    public void FilesGrid_RetainsOpenEditRemoveActions()
    {
        var buttonHandlers = LoadGrid().Descendants(Wpf + "Button")
            .Select(b => (string?)b.Attribute("Click")).ToArray();

        CollectionAssert.Contains(buttonHandlers, "OpenFileLink_Click");
        CollectionAssert.Contains(buttonHandlers, "EditFileLink_Click");
        CollectionAssert.Contains(buttonHandlers, "DeleteFileLink_Click");
    }
}
