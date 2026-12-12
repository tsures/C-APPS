using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;

namespace Suron.ProjectTracker.Views;

/// <summary>Manages the same relationship from either the project or the contact side.</summary>
public partial class ContactAssignmentsWindow : Window
{
    public sealed record Choice(long Id, string Label, string SearchText);
    private sealed record Snapshot(string Heading, List<Choice> Available, List<Choice> Assigned, string Notice);
    private readonly ProjectRepository _repository;
    private readonly long? _projectId;
    private readonly long? _contactId;
    private List<Choice> _available = [];
    private bool _busy;
    public bool HasChanges { get; private set; }

    public ContactAssignmentsWindow(ProjectRepository repository, long? projectId, long? contactId)
    {
        if (projectId.HasValue == contactId.HasValue || projectId is <= 0 || contactId is <= 0)
            throw new ArgumentException("יש לבחור פרויקט או איש קשר שמור.");
        _repository = repository;
        _projectId = projectId;
        _contactId = contactId;
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
    }

    private Snapshot ReadSnapshot()
    {
        if (_projectId is long projectId)
        {
            var project = _repository.GetProjects().FirstOrDefault(p => p.Id == projectId)
                ?? throw new InvalidOperationException("הפרויקט לא נמצא.");
            var contacts = _repository.GetContacts();
            var assigned = contacts.Where(c => c.Projects.Any(p => p.Id == projectId)).ToList();
            var ids = assigned.Select(c => c.Id).ToHashSet();
            return new Snapshot($"אנשי קשר · {project.Label}",
                contacts.Where(c => c.Active && !ids.Contains(c.Id))
                    .Select(c => new Choice(c.Id, ContactChoiceLabel(c), $"{c.FullName} {c.BusinessName} {c.EmailAddress} {c.Phone1} {c.Phone2} {c.Id}")).ToList(),
                assigned.Select(c => new Choice(c.Id, ContactChoiceLabel(c), c.Label)).ToList(),
                "אפשר לשייך רק אנשי קשר פעילים שאינם משויכים לפרויקט זה.");
        }
        var contact = _repository.GetContacts().FirstOrDefault(c => c.Id == _contactId)
            ?? throw new InvalidOperationException("איש הקשר לא נמצא.");
        var assignedIds = contact.Projects.Select(p => p.Id).ToHashSet();
        List<Choice> available = contact.Active ? _repository.GetProjects().Where(p => !assignedIds.Contains(p.Id))
            .Select(p => new Choice(p.Id, $"{p.Label} · {p.ActiveLabel}", $"{p.Code} {p.DisplayTitle} {p.CustomerName}")).ToList() : [];
        return new Snapshot($"פרויקטים · {contact.Label}", available,
            contact.Projects.Select(p => new Choice(p.Id, p.Label, p.Label)).ToList(),
            contact.Active ? "בחר פרויקט לשיוך. אפשר לשייך גם לפרויקט שאינו פעיל." : "איש הקשר אינו פעיל. יש להפעיל אותו לפני הוספת שיוכים.");
    }

    private static string ContactChoiceLabel(Suron.ProjectTracker.Models.ContactRecord contact)
    {
        var extra = !string.IsNullOrWhiteSpace(contact.EmailAddress) ? contact.EmailAddress : contact.Phone1;
        return $"{contact.Label}{(string.IsNullOrWhiteSpace(extra) ? "" : " · " + extra)} · #{contact.Id}";
    }

    private async Task LoadAsync(Action? mutation = null)
    {
        if (_busy) return;
        _busy = true;
        AssignmentFields.IsEnabled = RefreshButton.IsEnabled = CloseButton.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        StatusText.Text = "טוען נתונים...";
        bool changed = false;
        try
        {
            if (mutation is not null)
            {
                await Task.Run(mutation);
                changed = HasChanges = true;
            }
            var snapshot = await Task.Run(ReadSnapshot);
            AssignmentHeading.Text = snapshot.Heading;
            _available = snapshot.Available;
            AssignedList.ItemsSource = snapshot.Assigned;
            AssignedHeading.Text = $"שיוכים קיימים ({snapshot.Assigned.Count})";
            ApplySearch();
            StatusText.Text = snapshot.Notice;
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Contacts.Assignments", $"projectId={_projectId}; contactId={_contactId}; changed={changed}", ex);
            StatusText.Text = "";
            ErrorText.Text = changed ? $"השיוך עודכן, אך רענון הרשימה נכשל.\n{ex.Message}" : ex.Message;
            ErrorText.Visibility = Visibility.Visible;
            // Stale choices must not be used after a failed reload.
            _available = [];
            ApplySearch();
            AssignedList.ItemsSource = null;
        }
        finally
        {
            _busy = false;
            AssignmentFields.IsEnabled = RefreshButton.IsEnabled = CloseButton.IsEnabled = true;
            UpdateButtons();
        }
    }
    private void ApplySearch()
    {
        if (AvailableList is null || CandidateSearch is null) return;
        var term = CandidateSearch.Text.Trim();
        var matches = _available.Where(c => c.SearchText.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToList();
        AvailableList.ItemsSource = matches;
        AvailableHeading.Text = $"זמינים לשיוך ({matches.Count})";
        UpdateButtons();
    }
    private void CandidateSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplySearch();
    private void AssignmentSelection_Changed(object sender, SelectionChangedEventArgs e) => UpdateButtons();
    private void UpdateButtons()
    {
        if (AssignButton is not null) AssignButton.IsEnabled = !_busy && AvailableList?.SelectedItem is Choice;
        if (RemoveButton is not null) RemoveButton.IsEnabled = !_busy && AssignedList?.SelectedItem is Choice;
    }
    private async void Assign_Click(object sender, RoutedEventArgs e)
    {
        if (AvailableList.SelectedItem is Choice choice)
            await LoadAsync(() => _repository.AssignContact(_projectId ?? choice.Id, _contactId ?? choice.Id));
    }
    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (AssignedList.SelectedItem is not Choice choice) return;
        if (MessageBox.Show(this, "להסיר את השיוך שנבחר? הרשומות עצמן לא יימחקו.", "הסרת שיוך",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await LoadAsync(() => _repository.RemoveContactAssignment(_projectId ?? choice.Id, _contactId ?? choice.Id));
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
