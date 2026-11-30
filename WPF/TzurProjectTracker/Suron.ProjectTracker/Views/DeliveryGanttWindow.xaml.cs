using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Suron.ProjectTracker.ViewModels;

namespace Suron.ProjectTracker.Views;

// Keep the existing XAML/class name so the source files can be replaced in place.
public partial class DeliveryGanttWindow : UserControl
{
    private DeliveryGanttViewModel? _vm;

    public DeliveryGanttWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => AttachViewModel(DataContext as DeliveryGanttViewModel);
        Unloaded += (_, _) => AttachViewModel(null);
        DataContextChanged += (_, e) =>
        {
            if (IsLoaded)
                AttachViewModel(e.NewValue as DeliveryGanttViewModel);
        };
    }

    private void AttachViewModel(DeliveryGanttViewModel? viewModel)
    {
        if (_vm != null)
            _vm.PropertyChanged -= OnViewModeChanged;

        _vm = viewModel;
        if (_vm != null)
        {
            _vm.PropertyChanged += OnViewModeChanged;
            UpdateTimelineWidth();
        }
    }

    private void OnViewModeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DeliveryGanttViewModel.IsWeekly))
            UpdateTimelineWidth();
    }

    private void UpdateTimelineWidth()
    {
        TimelineColumn.MinWidth = _vm?.IsWeekly == true ? 245 : 682;
    }
}
