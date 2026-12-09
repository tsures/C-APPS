using System;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Views;

public partial class ProjectFileLinkEditorWindow : Window
{
    private readonly ProjectRepository _repository;
    private readonly long _projectId;
    private readonly long _linkId;
    private bool _isSaving;

    public ProjectFileLinkEditorWindow(ProjectRepository repository, long projectId, ProjectFileLinkRecord? existing = null)
    {
        InitializeComponent();
        _repository = repository;
        _projectId = projectId;
        if (existing is not null)
        {
            if (existing.ProjectId != projectId) throw new ArgumentException("הקישור אינו משויך לפרויקט זה.");
            _linkId = existing.Id;
            EditorHeading.Text = "עריכת קישור לקובץ";
            TargetBox.Text = existing.Target;
            DescriptionBox.Text = existing.Description;
        }
        Loaded += (_, _) => TargetBox.Focus();
        Closing += (_, e) => { if (_isSaving) e.Cancel = true; };
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "בחירת קובץ לקישור לפרויקט",
            Filter = "כל הקבצים (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) == true)
        {
            TargetBox.Text = dialog.FileName;
            ErrorText.Visibility = Visibility.Collapsed;
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_isSaving) return;
        ErrorText.Visibility = Visibility.Collapsed;
        if (!ProjectFileTarget.TryNormalize(TargetBox.Text, out var target))
        {
            ShowError("יש להזין נתיב מלא לקובץ או כתובת HTTP/HTTPS תקינה.");
            TargetBox.Focus();
            return;
        }
        var link = new ProjectFileLinkRecord
        {
            Id = _linkId, ProjectId = _projectId, Target = target,
            Description = DescriptionBox.Text.Trim()
        };
        _isSaving = true;
        FileFields.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        SaveButton.Content = "שומר...";
        bool saved = false;
        try
        {
            await Task.Run(() => _repository.SaveProjectFileLink(link));
            saved = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.FileLink.Save", $"projectId={_projectId}; linkId={_linkId}", ex);
            ShowError($"לא ניתן לשמור את הקישור.\n{ex.Message}");
        }
        finally
        {
            _isSaving = false;
            FileFields.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = true;
            SaveButton.Content = "שמור קישור";
        }
        if (saved) DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
