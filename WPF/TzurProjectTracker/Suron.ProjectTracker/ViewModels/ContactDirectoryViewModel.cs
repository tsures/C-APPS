using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.ViewModels;

public sealed class ContactDirectoryViewModel : ObservableObject
{
    private string _search = "";
    private int _statusIndex;
    private readonly ObservableCollection<ContactRecord> _contacts = [];
    public bool IsDirectory { get; }
    public bool IsProject => !IsDirectory;
    public bool CanManage { get; }
    public ICollectionView Contacts { get; }
    public string[] StatusOptions { get; } = ["כל הסטטוסים", "פעילים", "לא פעילים"];
    public string CountText => $"{Contacts.Cast<ContactRecord>().Count()} מתוך {_contacts.Count} אנשי קשר";
    public string Search
    {
        get => _search;
        set { if (SetProperty(ref _search, value ?? "")) ApplyFilter(); }
    }
    public int StatusIndex
    {
        get => _statusIndex;
        set { if (SetProperty(ref _statusIndex, value)) ApplyFilter(); }
    }
    public ContactDirectoryViewModel(long? projectId)
    {
        IsDirectory = !projectId.HasValue;
        CanManage = IsDirectory || projectId > 0;
        Contacts = CollectionViewSource.GetDefaultView(_contacts);
        Contacts.Filter = item => item is ContactRecord contact && Matches(contact);
    }
    public void ReplaceContacts(IEnumerable<ContactRecord> contacts)
    {
        // The bound DataGrid may query the view during collection-change notifications.
        // Do not defer refresh while modifying the source collection.
        _contacts.Clear();
        foreach (var contact in contacts) _contacts.Add(contact);
        Raise(nameof(CountText));
    }
    private void ApplyFilter()
    {
        Contacts.Refresh();
        Raise(nameof(CountText));
    }
    private bool Matches(ContactRecord contact)
    {
        if (IsDirectory && ((StatusIndex == 1 && !contact.Active) || (StatusIndex == 2 && contact.Active))) return false;
        var term = Search.Trim();
        return term.Length == 0 || contact.FullName.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
            contact.EmailAddress.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            contact.BusinessName.Contains(term, StringComparison.CurrentCultureIgnoreCase);
    }
}
