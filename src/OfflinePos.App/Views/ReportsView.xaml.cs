using System.Windows.Controls;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class ReportsView : UserControl
{
    public ReportsView() => InitializeComponent();

    private void Preset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: ComboBoxItem { Tag: string key } } box && key.Length > 0 && DataContext is ReportsViewModel vm)
        {
            vm.PresetCommand.Execute(key);
            box.SelectedIndex = 0;
        }
    }
}
