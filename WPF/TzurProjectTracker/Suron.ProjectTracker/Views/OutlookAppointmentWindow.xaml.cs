using System.Windows;
using Suron.ProjectTracker.ViewModels;

namespace Suron.ProjectTracker.Views;

public partial class OutlookAppointmentWindow : Window
{
    public OutlookAppointmentWindow(OutlookAppointmentViewModel viewModel, string dateLabel)
    {
        InitializeComponent();
        DataContext = viewModel;
        DialogHeading.Text = $"הוספת תאריך {dateLabel} ליומן Outlook";
        Loaded += (_, _) => SubjectBox.Focus();
    }
}
