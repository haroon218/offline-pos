using System.ComponentModel;
using System.Windows;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class MainWindow : Window
{
    public bool SigningOut { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (SigningOut) return;
        var vm = (MainViewModel)DataContext;
        if (vm.Items.FirstOrDefault(i => i.Key == "pos")?.Instance is PosViewModel pos && pos.HasItems &&
            !Dialogs.Confirm("There are items in the current bill. Close the application anyway?"))
        {
            e.Cancel = true;
            return;
        }
        if (AppHost.Session.OpenShift != null && AppHost.Session.Can(Core.Common.Permission.Pos) &&
            !Dialogs.Confirm("A shift is still open. You can close the shift from \"Shift / Day Close\" to count the cash.\n\nExit anyway?", "Shift still open", "Exit", "Stay"))
        {
            e.Cancel = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        ((MainViewModel)DataContext).StopTimer();
        if (!SigningOut) Application.Current.Shutdown();
    }
}
