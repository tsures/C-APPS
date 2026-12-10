"""Offline XAML/navigation checks for the second calendar screen, not a WPF runtime test."""
from pathlib import Path
from lxml import etree

app = Path(__file__).resolve().parents[1] / 'Suron.ProjectTracker'
ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation', 'v': 'clr-namespace:Suron.ProjectTracker.Views'}
main = etree.parse(str(app / 'Views/MainWindow.xaml'))
assert main.xpath('//w:Border[@*[local-name()="Name"]="Sidebar"]//w:Button[@Command="{Binding NavigateCommand}"][@CommandParameter="MasterGantt"]', namespaces=ns), 'Master Gantt navigation missing'
assert main.xpath('//w:ComboBox[@*[local-name()="Name"]="MobileNavigation"]/w:ComboBoxItem[@Tag="MasterGantt"]', namespaces=ns)
assert main.xpath('//w:Grid[@Visibility="{Binding IsMasterGantt, Converter={StaticResource BoolVisibility}}"]//v:DeliveryGanttWindow[@DataContext="{Binding MasterGantt}"]', namespaces=ns)
assert main.xpath('//w:Grid[@Visibility="{Binding IsDeliveryGantt, Converter={StaticResource BoolVisibility}}"]//v:DeliveryGanttWindow[@DataContext="{Binding DeliveryGantt}"]', namespaces=ns)
vm = (app / 'ViewModels/MainViewModel.cs').read_text(encoding='utf8')
for token in ('MasterGantt = new DeliveryGanttViewModel(repository, isHierarchy: true)', 'Raise(nameof(IsMasterGantt))', 'MasterGantt.LoadAsync()', 'MasterGantt.UpdateProjects(_allProjects)'):
    assert token in vm, token
view = etree.parse(str(app / 'Views/DeliveryGanttWindow.xaml'))
assert view.xpath('//w:Border[@Style="{StaticResource HierarchyRoleBadge}"]//w:TextBlock[@Text="{Binding Project.ProjectRole}"]', namespaces=ns)
assert view.xpath('//w:Grid[@Visibility="{Binding IsHierarchy, Converter={StaticResource BoolVisibility}}"]//w:Path[@Style="{StaticResource HierarchyDeliveryMarker}"]', namespaces=ns)
assert view.xpath('//w:Grid[@Visibility="{Binding IsHierarchy, Converter={StaticResource BoolVisibility}}"]//w:Ellipse[@Style="{StaticResource HierarchyFollowUpMarker}"]', namespaces=ns)
assert view.xpath('//w:Button[@Command="{Binding DataContext.EditProjectCommand, RelativeSource={RelativeSource AncestorType={x:Type Window}}}"][@CommandParameter="{Binding Project}"]', namespaces=ns)
assert view.xpath('//w:DataGrid[@CanUserSortColumns="False"]', namespaces=ns), 'Hierarchy must not be flattened by column sorting'
print('Master Gantt navigation, hierarchy labels, independent markers and existing project editor wiring: OK')
