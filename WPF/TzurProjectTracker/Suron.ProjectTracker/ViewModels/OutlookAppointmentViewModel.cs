using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;
using Suron.ProjectTracker.Services;

namespace Suron.ProjectTracker.ViewModels;

public sealed class OutlookAppointmentViewModel : ObservableObject
{
    private readonly OutlookCalendarService _calendarService;
    private readonly RelayCommand _openCommand;
    private DateTime? _selectedDate;
    private string _subject;
    private int _hour;
    private int _minute;
    private int _durationMinutes;
    private OutlookTargetOption? _selectedTarget;
    private string _statusMessage = string.Empty;
    private bool _hasError;
    private bool _isOpening;

    public OutlookAppointmentViewModel(OutlookCalendarService calendarService, string subject, DateTime selectedDate)
    {
        _calendarService = calendarService ?? throw new ArgumentNullException(nameof(calendarService));
        DateTime now = DateTime.Now;
        _selectedDate = selectedDate.Date;
        _subject = subject;
        _hour = now.Hour;
        _minute = now.Minute;
        _durationMinutes = 60;

        Hours = Enumerable.Range(0, 24).ToArray();
        Minutes = Enumerable.Range(0, 60).ToArray();
        Durations = new[] { 15, 30, 45, 60, 90, 120 };
        Targets = new[]
        {
            new OutlookTargetOption(OutlookTarget.Classic, "Classic Outlook (desktop)"),
            new OutlookTargetOption(OutlookTarget.NewWorkOrSchool, "New Outlook - Microsoft 365 (web)"),
            new OutlookTargetOption(OutlookTarget.NewPersonal, "New Outlook - Personal (web)")
        };

        _selectedTarget = Targets[1];
        _openCommand = new RelayCommand(_ => OpenAppointment(), _ => !_isOpening);
    }

    public IReadOnlyList<int> Hours { get; }
    public IReadOnlyList<int> Minutes { get; }
    public IReadOnlyList<int> Durations { get; }
    public IReadOnlyList<OutlookTargetOption> Targets { get; }
    public ICommand OpenCommand => _openCommand;

    public DateTime? SelectedDate
    {
        get => _selectedDate;
        set => SetProperty(ref _selectedDate, value);
    }

    public string Subject
    {
        get => _subject;
        set => SetProperty(ref _subject, value);
    }

    public int Hour
    {
        get => _hour;
        set => SetProperty(ref _hour, value);
    }

    public int Minute
    {
        get => _minute;
        set => SetProperty(ref _minute, value);
    }

    public int DurationMinutes
    {
        get => _durationMinutes;
        set => SetProperty(ref _durationMinutes, value);
    }

    public OutlookTargetOption? SelectedTarget
    {
        get => _selectedTarget;
        set => SetProperty(ref _selectedTarget, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    private void OpenAppointment()
    {
        if (!SelectedDate.HasValue)
        {
            ShowError("יש לבחור תאריך לאירוע.");
            return;
        }

        if (SelectedTarget == null)
        {
            ShowError("יש לבחור גרסת Outlook.");
            return;
        }

        if (string.IsNullOrWhiteSpace(Subject))
        {
            ShowError("יש להזין כותרת לאירוע.");
            return;
        }

        if (DurationMinutes <= 0)
        {
            ShowError("יש לבחור משך אירוע תקין.");
            return;
        }

        _isOpening = true;
        _openCommand.Refresh();
        try
        {
            DateTime start = SelectedDate.Value.Date.AddHours(Hour).AddMinutes(Minute);
            var appointment = new OutlookAppointment(Subject, start, DurationMinutes);
            _calendarService.OpenAppointment(appointment, SelectedTarget.Value);
            HasError = false;
            StatusMessage = SelectedTarget.Value == OutlookTarget.Classic
                ? "טיוטת האירוע נשלחה ל-Outlook הקלאסי. יש לבחור 'שמור וסגור' ב-Outlook כדי להוסיף אותה ליומן."
                : "דף יצירת האירוע נפתח בדפדפן. יש לבחור 'שמור' ב-Outlook כדי להוסיף אותו ליומן.";
            AppLog.Info("UI.Project.Calendar", $"Outlook handoff requested; target={SelectedTarget.Value}; start={start:yyyy-MM-dd HH:mm}; duration={DurationMinutes}");
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.Calendar", "Outlook calendar handoff failed", ex);
            ShowError("לא ניתן לפתוח את האירוע ב-Outlook: " + ex.Message);
        }
        finally
        {
            _isOpening = false;
            _openCommand.Refresh();
        }
    }

    private void ShowError(string message)
    {
        HasError = true;
        StatusMessage = message;
    }
}
