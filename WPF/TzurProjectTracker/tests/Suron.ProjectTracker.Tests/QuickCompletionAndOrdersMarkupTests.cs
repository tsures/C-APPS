using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Tests;

[TestClass]
public sealed class QuickCompletionAndOrdersMarkupTests
{
    private static string Load(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));

    [TestMethod]
    public void MainGridAndCompactCards_ExposeCompletionCheckboxes()
    {
        var xaml = Load("MainWindow.xaml");
        StringAssert.Contains(xaml, "ProjectCompletion_Click");
        StringAssert.Contains(xaml, "TaskCompletion_Click");
        StringAssert.Contains(xaml, "IsCompleted, Mode=OneWay");
    }

    [TestMethod]
    public void ProjectEditor_ExposesOrderLinesTab()
    {
        var xaml = Load("ProjectEditorWindow.xaml");
        StringAssert.Contains(xaml, "views:ProjectOrderLinesView");
        StringAssert.Contains(xaml, "OrderLinesView");
    }

    [TestMethod]
    public void OrderLinesView_ProgressBarUsesOneWayBindingForReadOnlyProgress()
    {
        var document = XDocument.Parse(Load("ProjectOrderLinesView.xaml"));
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var progressBars = document.Descendants(presentation + "ProgressBar").ToArray();

        Assert.AreEqual(1, progressBars.Length);
        Assert.AreEqual("{Binding ProgressPercent, Mode=OneWay}",
            progressBars[0].Attribute("Value")?.Value);

        var progressProperty = typeof(ProjectOrderLineRecord)
            .GetProperty(nameof(ProjectOrderLineRecord.ProgressPercent));
        Assert.IsNotNull(progressProperty);
        Assert.IsFalse(progressProperty.CanWrite);
    }

    [TestMethod]
    public void OrderLinesView_ShowsOrderedDeliveredRemainingAndApproval()
    {
        var xaml = Load("ProjectOrderLinesView.xaml");
        StringAssert.Contains(xaml, "{Binding OrderedQuantity");
        StringAssert.Contains(xaml, "{Binding DeliveredQuantity");
        StringAssert.Contains(xaml, "{Binding RemainingQuantity");
        StringAssert.Contains(xaml, "{Binding ApprovalStatus");
    }
}
