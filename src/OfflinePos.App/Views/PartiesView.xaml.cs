using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class PartiesView : UserControl
{
    public PartiesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is PartiesViewModel vm)
                LimitColumn.Visibility = vm.IsCustomer ? Visibility.Visible : Visibility.Collapsed;
        };
    }

    private void Grid_DoubleClick(object sender, MouseButtonEventArgs e) => (DataContext as PartiesViewModel)?.EditCommand.Execute(null);
}
