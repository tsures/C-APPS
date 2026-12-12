using System;
using System.Threading.Tasks;
using System.Windows;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Views;

public partial class ContactEditorWindow : Window
{
    private readonly ProjectRepository _repository;
    private readonly ContactRecord _contact;
    private readonly long? _projectId;
    private bool _isSaving;

    public ContactEditorWindow(ProjectRepository repository, ContactRecord? existing = null, long? projectId = null)
    {
        InitializeComponent();
        _repository = repository;
        _projectId = projectId;
        _contact = existing is null ? new ContactRecord() : new ContactRecord
        {
            Id = existing.Id, FullName = existing.FullName, BusinessName = existing.BusinessName,
            EmailAddress = existing.EmailAddress, Phone1 = existing.Phone1, Phone2 = existing.Phone2, Active = existing.Active
        };
        DataContext = _contact;
        EditorHeading.Text = existing is null ? "איש קשר חדש" : "עריכת איש קשר";
        EditorNotice.Text = projectId.HasValue ? "איש הקשר יתווסף לספר אנשי הקשר וישויך לפרויקט זה בעת השמירה."
            : existing is null ? "איש קשר חדש יוגדר כפעיל. אפשר לשייך אותו לפרויקטים בהמשך."
            : "הפרטים המעודכנים יחולו על כל הפרויקטים המשויכים לאיש הקשר.";
        Loaded += (_, _) => FullNameBox.Focus();
        Closing += (_, e) => { if (_isSaving) e.Cancel = true; };
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_isSaving) return;
        ErrorText.Visibility = Visibility.Collapsed;
        if (ContactRules.Validate(_contact) is string validationError)
        {
            ShowError(validationError);
            return;
        }
        _isSaving = true;
        ContactFields.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        SaveButton.Content = "שומר...";
        bool saved = false;
        try
        {
            await Task.Run(() => _repository.SaveContact(_contact, _projectId));
            saved = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Contacts.Save", $"contactId={_contact.Id}; projectId={_projectId}", ex);
            ShowError(ex.Message);
        }
        finally
        {
            _isSaving = false;
            ContactFields.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = true;
            SaveButton.Content = "שמור";
        }
        if (saved) DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
