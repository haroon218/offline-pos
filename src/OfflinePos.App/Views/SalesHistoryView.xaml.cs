using System.Windows.Controls;
using System.Windows.Input;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class SalesHistoryView : UserControl
{
    public SalesHistoryView() => InitializeComponent();

    private void Sales_DoubleClick(object sender, MouseButtonEventArgs e) =>
        (DataContext as SalesHistoryViewModel)?.OpenCommand.Execute(null);
}
