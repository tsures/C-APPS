using System.IO;
using System.Text;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Suron.ProjectTracker.Infrastructure;

namespace Suron.ProjectTracker.Reports;

internal static class ProjectReportPdfService
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);

    // WebView2 is a UI-thread-affine control. Only the HTML/data preparation runs on a worker.
    public static async Task ExportAsync(Panel host, string html, string destination)
    {
        host.Dispatcher.VerifyAccess();
        var fullPath = Path.GetFullPath(destination);
        var temporaryPdf = Path.Combine(Path.GetDirectoryName(fullPath)!, $".suron-report-{Guid.NewGuid():N}.pdf");
        var reportUri = $"https://suron-report.invalid/{Guid.NewGuid():N}/report.html";
        using var browser = new WebView2 { Focusable = false, IsHitTestVisible = false };
        host.Children.Add(browser);
        try
        {
            var userDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Suron", "ProjectTracker", "ReportRenderer");
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder).WaitAsync(StartupTimeout);
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await browser.EnsureCoreWebView2Async(environment, options).WaitAsync(StartupTimeout);
            var core = browser.CoreWebView2;
            core.Settings.IsScriptEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;

            // Supply the document in memory; no temporary HTML and no network request for report data.
            var bytes = Encoding.UTF8.GetBytes(html);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, args) =>
            {
                if (string.Equals(args.Request.Uri, reportUri, StringComparison.Ordinal))
                {
                    args.Response = environment.CreateWebResourceResponse(new MemoryStream(bytes, writable: false),
                        200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
                }
                else
                {
                    args.Response = environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "");
                }
            };
            core.NavigationStarting += (_, args) => args.Cancel = !string.Equals(args.Uri, reportUri, StringComparison.Ordinal);
            core.NewWindowRequested += (_, args) => args.Handled = true;
            var navigation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted += (_, args) =>
            {
                if (args.IsSuccess) navigation.TrySetResult(true);
                else navigation.TrySetException(new InvalidOperationException($"טעינת הדוח נכשלה: {args.WebErrorStatus}"));
            };
            core.ProcessFailed += (_, args) => navigation.TrySetException(new InvalidOperationException($"מנוע הדוח נכשל: {args.ProcessFailedKind}"));
            core.Navigate(reportUri);
            await navigation.Task.WaitAsync(StartupTimeout);

            var settings = environment.CreatePrintSettings();
            settings.Orientation = CoreWebView2PrintOrientation.Portrait;
            settings.PageWidth = 210.0 / 25.4;
            settings.PageHeight = 297.0 / 25.4;
            settings.MarginTop = 13.0 / 25.4;
            settings.MarginBottom = 15.0 / 25.4;
            settings.MarginLeft = settings.MarginRight = 13.0 / 25.4;
            settings.ShouldPrintBackgrounds = true;
            settings.ShouldPrintHeaderAndFooter = false;
            if (!await core.PrintToPdfAsync(temporaryPdf, settings))
                throw new IOException("מנוע הדוח לא הצליח לייצא PDF.");

            // Do not touch the requested destination until printing has completed successfully.
            await Task.Run(() =>
            {
                using (var input = File.OpenRead(temporaryPdf))
                {
                    Span<byte> signature = stackalloc byte[5];
                    if (input.Read(signature) != signature.Length || !signature.SequenceEqual("%PDF-"u8))
                        throw new IOException("קובץ ה-PDF שהופק אינו תקין.");
                }
                File.Move(temporaryPdf, fullPath, overwrite: true);
            });
        }
        finally
        {
            host.Children.Remove(browser);
            // On failure, remove the staging file without masking the original exception.
            try { File.Delete(temporaryPdf); }
            catch (Exception ex) { AppLog.Warn("UI.Project.ExportPdf", $"Could not remove staging PDF: {ex.GetType().Name}"); }
        }
    }
}
