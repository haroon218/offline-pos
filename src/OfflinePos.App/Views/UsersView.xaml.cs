using System.Windows.Controls;
using System.Windows.Input;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class UsersView : UserControl
{
    public UsersView() => InitializeComponent();
    private void Grid_DoubleClick(object sender, MouseButtonEventArgs e) => (DataContext as UsersViewModel)?.EditUserCommand.Execute(null);
}
