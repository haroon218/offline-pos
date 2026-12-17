using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class ItemsView : UserControl
{
    public ItemsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ItemsViewModel vm && !vm.ShowCost) CostColumn.Visibility = Visibility.Collapsed;
        };
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (ItemsTab == null) return;
        var tab = (sender as FrameworkElement)?.Tag as string;
        ItemsTab.Visibility = tab == "0" ? Visibility.Visible : Visibility.Collapsed;
        CategoriesTab.Visibility = tab == "1" ? Visibility.Visible : Visibility.Collapsed;
        UnitsTab.Visibility = tab == "2" ? Visibility.Visible : Visibility.Collapsed;
        ShelvesTab.Visibility = tab == "3" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Items_DoubleClick(object sender, MouseButtonEventArgs e) => (DataContext as ItemsViewModel)?.EditCommand.Execute(null);
    private void Units_DoubleClick(object sender, MouseButtonEventArgs e) => (DataContext as ItemsViewModel)?.EditUnitCommand.Execute(null);
}
