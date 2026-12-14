using System.Windows;
using System.Windows.Controls;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class StockAdjustmentsView : UserControl
{
    public StockAdjustmentsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is StockAdjustmentsViewModel { ShowCost: false }) ValueColumn.Visibility = Visibility.Collapsed;
        };
    }
}
