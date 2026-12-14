using System.Windows;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;

namespace OfflinePos.App.Views;

public partial class ChangePasswordWindow : Window
{
    private readonly int _userId;
    private readonly string? _knownCurrent;

    public ChangePasswordWindow(int userId, string? currentPassword = null, bool forced = false)
    {
        InitializeComponent();
        _userId = userId;
        _knownCurrent = currentPassword;
        if (currentPassword != null) CurrentPanel.Visibility = Visibility.Collapsed;
        if (forced) Intro.Text = "For security, please replace the default password before you continue.";
        Loaded += (_, _) => (currentPassword != null ? NewBox : CurrentBox).Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (NewBox.Password != ConfirmBox.Password)
        {
            ShowError("The new passwords do not match.");
            return;
        }
        try
        {
            AppHost.Users.ChangeOwnPassword(_userId, _knownCurrent ?? CurrentBox.Password, NewBox.Password);
            DialogResult = true;
        }
        catch (BusinessException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string m)
    {
        ErrorText.Text = m;
        ErrorText.Visibility = Visibility.Visible;
    }
}
