using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Views;

public partial class ProjectOrderLinesView : UserControl
{
    private ProjectRepository? _repository;
    private long _projectId;
    private bool _busy;
    private long _loadedLineId;
    private int _deliveryLoadVersion;
    public bool IsChanging => _busy;

    public ProjectOrderLinesView()
    {
        InitializeComponent();
        DeliveryTypeCombo.ItemsSource = DeliveryRules.Types;
        DeliveryStateCombo.ItemsSource = DeliveryRules.States;
        ApprovalCombo.ItemsSource = DeliveryRules.Approvals;
        ResetDeliveryFields();
        Loaded += async (_, _) => await RefreshLinesAsync();
    }

    public void Configure(ProjectRepository repository, long projectId)
    {
        _repository = repository;
        _projectId = projectId;
        LineActionsPanel.IsEnabled = projectId > 0;
        DeliveryActionsPanel.IsEnabled = false;
        if (projectId == 0)
            NoticeText.Text = "יש לשמור את הפרויקט לפני הוספת שורות הזמנה. הכמות הישנה בפרויקט נשמרת בנפרד ולא מפוצלת אוטומטית.";
        else
            NoticeText.Text = "הכמות הישנה בפרויקט נשארת ללא שינוי. שורות ההזמנה מנוהלות בנפרד; אספקה מתוכננת אינה נחשבת לסופקה בפועל.";
    }

    private static bool TryQuantity(string input, out double value) =>
        (double.TryParse(input.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out value) ||
         double.TryParse(input.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value)) &&
        DeliveryRules.IsValidQuantity(value);

    private async Task RefreshLinesAsync(long? selectLineId = null)
    {
        if (_repository == null || _projectId <= 0 || _busy) return;
        try
        {
            var lines = await Task.Run(() => _repository.GetProjectOrderLines(_projectId));
            _loadedLineId = 0;
            LinesGrid.ItemsSource = lines;
            LinesGrid.SelectedItem = selectLineId.HasValue
                ? lines.FirstOrDefault(x => x.Id == selectLineId.Value)
                : null;
            if (LinesGrid.SelectedItem == null)
            {
                DeliveriesGrid.ItemsSource = null;
                DeliveryActionsPanel.IsEnabled = false;
                LineSummaryText.Text = "בחרו שורת הזמנה כדי לרשום אספקות.";
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.ProjectOrderLines.Refresh", "Unable to load order details", ex);
            ShowError(ex);
        }
    }

    private async void LinesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LinesGrid.SelectedItem is not ProjectOrderLineRecord line)
        {
            DeliveryActionsPanel.IsEnabled = false;
            DeliveriesGrid.ItemsSource = null;
            return;
        }
        LineItemBox.Text = line.ItemName;
        LineQuantityBox.Text = line.OrderedQuantity.ToString("0.###", CultureInfo.CurrentCulture);
        LineSummaryText.Text = $"{line.ItemName} · הוזמן {line.OrderedQuantity:0.###} · סופק {line.DeliveredQuantity:0.###} · נותר {line.RemainingQuantity:0.###}";
        DeliveryActionsPanel.IsEnabled = !_busy;
        ResetDeliveryFields();
        await RefreshDeliveriesAsync(line.Id);
    }

    private async Task RefreshDeliveriesAsync(long lineId, long? selectedDeliveryId = null)
    {
        if (_repository == null || lineId <= 0) return;
        _loadedLineId = lineId;
        var loadVersion = ++_deliveryLoadVersion;
        try
        {
            var deliveries = await Task.Run(() => _repository.GetProjectDeliveries(lineId));
            if (_loadedLineId != lineId || loadVersion != _deliveryLoadVersion) return;
            DeliveriesGrid.ItemsSource = deliveries;
            DeliveriesGrid.SelectedItem = selectedDeliveryId.HasValue
                ? deliveries.FirstOrDefault(d => d.Id == selectedDeliveryId.Value)
                : null;
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.ProjectOrderLines.Refresh", "Unable to load order details", ex);
            ShowError(ex);
        }
    }

    private void DeliveriesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeliveriesGrid.SelectedItem is not ProjectDeliveryRecord delivery) return;
        DeliveryDatePicker.SelectedDate = delivery.DeliveryDate;
        DeliveryQuantityBox.Text = delivery.Quantity.ToString("0.###", CultureInfo.CurrentCulture);
        DeliveryTypeCombo.SelectedItem = delivery.DeliveryType;
        DeliveryStateCombo.SelectedItem = delivery.DeliveryState;
        ApprovalCombo.SelectedItem = delivery.ApprovalStatus;
    }

    private void ResetDeliveryFields()
    {
        DeliveryDatePicker.SelectedDate = DateTime.Today;
        DeliveryQuantityBox.Clear();
        DeliveryTypeCombo.SelectedItem = DeliveryRules.Types[1];
        DeliveryStateCombo.SelectedItem = DeliveryRules.Planned;
        ApprovalCombo.SelectedItem = DeliveryRules.NoApproval;
    }

    private void NewLine_Click(object sender, RoutedEventArgs e)
    {
        LinesGrid.SelectedItem = null;
        LineItemBox.Clear();
        LineQuantityBox.Clear();
        LineItemBox.Focus();
    }

    private async void SaveLine_Click(object sender, RoutedEventArgs e)
    {
        if (_repository == null || _projectId <= 0) return;
        if (!TryQuantity(LineQuantityBox.Text, out var quantity))
        {
            MessageBox.Show("יש להזין כמות חיובית תקינה.", "בדיקת נתונים", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var line = new ProjectOrderLineRecord
        {
            Id = (LinesGrid.SelectedItem as ProjectOrderLineRecord)?.Id ?? 0,
            ProjectId = _projectId, ItemName = LineItemBox.Text.Trim(), OrderedQuantity = quantity
        };
        await ExecuteChangeAsync(() => _repository.SaveProjectOrderLine(line), () => RefreshLinesAsync(line.Id));
    }

    private async void DeleteLine_Click(object sender, RoutedEventArgs e)
    {
        if (_repository == null || LinesGrid.SelectedItem is not ProjectOrderLineRecord line) return;
        if (MessageBox.Show($"למחוק את שורת ההזמנה '{line.ItemName}'?", "אישור מחיקה",
            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await ExecuteChangeAsync(() => _repository.DeleteProjectOrderLine(_projectId, line.Id), () => RefreshLinesAsync());
    }

    private void NewDelivery_Click(object sender, RoutedEventArgs e)
    {
        DeliveriesGrid.SelectedItem = null;
        ResetDeliveryFields();
        DeliveryQuantityBox.Focus();
    }

    private async void SaveDelivery_Click(object sender, RoutedEventArgs e)
    {
        if (_repository == null || LinesGrid.SelectedItem is not ProjectOrderLineRecord line) return;
        if (!TryQuantity(DeliveryQuantityBox.Text, out var quantity) || !DeliveryDatePicker.SelectedDate.HasValue)
        {
            MessageBox.Show("יש להזין כמות חיובית ותאריך אספקה.", "בדיקת נתונים", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var delivery = new ProjectDeliveryRecord
        {
            Id = (DeliveriesGrid.SelectedItem as ProjectDeliveryRecord)?.Id ?? 0,
            OrderLineId = line.Id, Quantity = quantity,
            DeliveryDate = DeliveryDatePicker.SelectedDate.Value,
            DeliveryType = DeliveryTypeCombo.SelectedItem as string ?? "",
            DeliveryState = DeliveryStateCombo.SelectedItem as string ?? "",
            ApprovalStatus = ApprovalCombo.SelectedItem as string ?? ""
        };
        await ExecuteChangeAsync(() => _repository.SaveProjectDelivery(delivery),
            async () => { await RefreshLinesAsync(line.Id); await RefreshDeliveriesAsync(line.Id, delivery.Id); });
    }

    private async void DeleteDelivery_Click(object sender, RoutedEventArgs e)
    {
        if (_repository == null || LinesGrid.SelectedItem is not ProjectOrderLineRecord line ||
            DeliveriesGrid.SelectedItem is not ProjectDeliveryRecord delivery) return;
        if (MessageBox.Show($"למחוק אספקה של {delivery.Quantity:0.###} יחידות?", "אישור מחיקה",
            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await ExecuteChangeAsync(() => _repository.DeleteProjectDelivery(line.Id, delivery.Id),
            async () => { await RefreshLinesAsync(line.Id); await RefreshDeliveriesAsync(line.Id); });
    }

    private async Task ExecuteChangeAsync(Action change, Func<Task> reload)
    {
        if (_busy) return;
        _busy = true;
        LinesGrid.IsEnabled = DeliveriesGrid.IsEnabled = false;
        LineActionsPanel.IsEnabled = DeliveryActionsPanel.IsEnabled = false;
        try
        {
            await Task.Run(change);
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.ProjectOrderLines.Save", "Order change failed", ex);
            ShowError(ex);
            return;
        }
        finally
        {
            _busy = false;
            LinesGrid.IsEnabled = DeliveriesGrid.IsEnabled = true;
            LineActionsPanel.IsEnabled = _projectId > 0;
            DeliveryActionsPanel.IsEnabled = LinesGrid.SelectedItem != null;
        }
        await reload();
    }

    private void ShowError(Exception ex)
    {
        MessageBox.Show(Window.GetWindow(this), ex.Message, "שגיאה בשורות הזמנה / אספקות",
            MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
