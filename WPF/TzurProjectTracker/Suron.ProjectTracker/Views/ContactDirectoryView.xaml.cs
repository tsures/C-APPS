using System;
using System.Diagnostics;
using System.Net.Mail;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;
using Suron.ProjectTracker.ViewModels;

namespace Suron.ProjectTracker.Views;

public partial class ContactDirectoryView : UserControl
{
    private ProjectRepository? _repository;
    private ContactDirectoryViewModel? _vm;
    private long? _projectId;
    private bool _refreshPending;
    public bool IsBusy { get; private set; }
    public bool IsChanging { get; private set; }
    public event Action? ContactsChanged;

    public ContactDirectoryView()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (IsVisible) await RefreshAsync(); };
        IsVisibleChanged += async (_, _) => { if (IsLoaded && IsVisible) await RefreshAsync(); };
    }

    public void Configure(ProjectRepository repository, long? projectId = null)
    {
        _repository = repository;
        _projectId = projectId;
        _vm = new ContactDirectoryViewModel(projectId);
        DataContext = _vm;
        AssignedProjectsColumn.Visibility = projectId.HasValue ? Visibility.Collapsed : Visibility.Visible;
        if (projectId.HasValue)
        {
            ContactsGrid.MaxHeight = 300;
            ContactActionsColumn.Width = new DataGridLength(155);
        }
        ContextNotice.Text = projectId == 0
            ? "יש לשמור את הפרויקט לפני יצירת אנשי קשר או שיוכם. שיוך אנשי קשר אינו חובה."
            : projectId.HasValue ? "פרטי איש הקשר משותפים לכל הפרויקטים. השיוכים נשמרים בנפרד משמירת פרטי הפרויקט."
            : "ספר אנשי הקשר המשותף לכל הפרויקטים. ביטול פעילות אפשרי רק לאחר הסרת כל השיוכים.";
        if (IsLoaded && IsVisible) _ = RefreshAsync();
    }

    public Task RefreshAsync() => RunAsync(null);

    private async Task RunAsync(Func<Task<bool>>? change)
    {
        if (_repository is null || _vm is null || !_vm.CanManage) return;
        if (IsBusy)
        {
            if (change is null) _refreshPending = true;
            return;
        }
        IsBusy = true;
        IsChanging = change is not null;
        ContactToolbar.IsEnabled = ContactsGrid.IsEnabled = false;
        BusyText.Text = change is null ? "טוען נתונים..." : "מעדכן אנשי קשר...";
        BusyText.Visibility = Visibility.Visible;
        ErrorText.Visibility = Visibility.Collapsed;
        bool changed = false;
        try
        {
            if (change is not null) changed = await change();
            _refreshPending = false;
            var contacts = await Task.Run(() => _repository.GetContacts(_projectId));
            _vm.ReplaceContacts(contacts);
        }
        catch (Exception ex)
        {
            _refreshPending = false;
            AppLog.Error("UI.Contacts", $"projectId={_projectId}; changed={changed}", ex);
            ErrorText.Text = changed ? $"השינוי נשמר, אך רענון הרשימה נכשל.\n{ex.Message}" : ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            IsBusy = false;
            IsChanging = false;
            ContactToolbar.IsEnabled = ContactsGrid.IsEnabled = true;
            BusyText.Visibility = Visibility.Collapsed;
        }
        if (changed) ContactsChanged?.Invoke();
        if (_refreshPending)
        {
            _refreshPending = false;
            if (IsVisible) await RefreshAsync();
        }
    }

    private Window Host => Window.GetWindow(this) ?? throw new InvalidOperationException("חלון אנשי הקשר אינו זמין.");
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void NewContact_Click(object sender, RoutedEventArgs e) => await RunAsync(() =>
        Task.FromResult(new ContactEditorWindow(_repository!, null, _projectId) { Owner = Host }.ShowDialog() == true));
    private async void EditContact_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ContactRecord contact })
            await RunAsync(() => Task.FromResult(new ContactEditorWindow(_repository!, contact) { Owner = Host }.ShowDialog() == true));
    }
    private void OpenEmail_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Hyperlink { DataContext: ContactRecord contact }) return;
        var email = contact.EmailAddress?.Trim();
        if (string.IsNullOrEmpty(email)) return;

        if (!MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(Host, "כתובת הדוא״ל אינה תקינה.", "פתיחת הודעת דוא״ל",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            // Encode address components separately to prevent mailto header/query injection.
            var target = $"mailto:{Uri.EscapeDataString(address.User)}@{Uri.EscapeDataString(address.Host)}";
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            AppLog.Info("UI.Contacts.OpenEmail", $"contactId={contact.Id}; mailto request submitted to Windows");
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Contacts.OpenEmail", $"contactId={contact.Id}; mailto launch failed", ex);
            MessageBox.Show(Host,
                "לא ניתן לפתוח הודעת דוא״ל חדשה. יש לוודא ש-Outlook מוגדר ב-Windows כיישום ברירת המחדל עבור קישורי MAILTO.",
                "פתיחת הודעת דוא״ל", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    private async void AssignExisting_Click(object sender, RoutedEventArgs e)
    {
        if (_projectId is long projectId && projectId > 0)
            await RunAsync(() => ShowAssignments(projectId, null));
    }
    private async void ManageAssignments_Click(object sender, RoutedEventArgs e)
    {
        if (!_projectId.HasValue && sender is FrameworkElement { DataContext: ContactRecord contact })
            await RunAsync(() => ShowAssignments(null, contact.Id));
    }
    private Task<bool> ShowAssignments(long? projectId, long? contactId)
    {
        var dialog = new ContactAssignmentsWindow(_repository!, projectId, contactId) { Owner = Host };
        dialog.ShowDialog();
        return Task.FromResult(dialog.HasChanges);
    }
    private async void ToggleActive_Click(object sender, RoutedEventArgs e)
    {
        if (_projectId.HasValue || sender is not FrameworkElement { DataContext: ContactRecord contact }) return;
        if (MessageBox.Show(Host, contact.Active ? "לבטל את פעילות איש הקשר? אם קיימים שיוכים לפרויקטים הפעולה תיחסם." : "להפעיל מחדש את איש הקשר?",
            "ניהול אנשי קשר", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunAsync(async () => { await Task.Run(() => _repository!.SetContactActive(contact.Id, !contact.Active)); return true; });
    }
    private async void RemoveAssignment_Click(object sender, RoutedEventArgs e)
    {
        if (_projectId is not long projectId || sender is not FrameworkElement { DataContext: ContactRecord contact }) return;
        if (MessageBox.Show(Host, "להסיר את שיוך איש הקשר לפרויקט? איש הקשר יישאר בספר אנשי הקשר.",
            "הסרת שיוך", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunAsync(async () => { await Task.Run(() => _repository!.RemoveContactAssignment(projectId, contact.Id)); return true; });
    }
}
