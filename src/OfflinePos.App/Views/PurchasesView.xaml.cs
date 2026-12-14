using System.Windows.Controls;
using System.Windows.Input;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class PurchasesView : UserControl
{
    public PurchasesView() => InitializeComponent();
    private void Grid_DoubleClick(object sender, MouseButtonEventArgs e) => (DataContext as PurchasesViewModel)?.OpenCommand.Execute(null);
}
