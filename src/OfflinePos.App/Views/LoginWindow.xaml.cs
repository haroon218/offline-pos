using System.Windows;
using OfflinePos.App.Infrastructure;

namespace OfflinePos.App.Views;

public partial class LoginWindow : Window
{
    private int _failures;

    public LoginWindow()
    {
        InitializeComponent();
        var s = AppHost.Session;
        Title = $"{s.ShopName} — {Loc.T("Sign in")}";
        ShopNameText.Text = s.ShopName.ToUpperInvariant();
        TaglineText.Text = s.Tagline;
        TaglineText.Visibility = string.IsNullOrWhiteSpace(s.Tagline) ? Visibility.Collapsed : Visibility.Visible;
        PhoneText.Text = s.Setting(OfflinePos.Core.Data.SettingKeys.ShopPhone);
        AddressText.Text = s.Setting(OfflinePos.Core.Data.SettingKeys.ShopAddress);
        PhoneRow.Visibility = string.IsNullOrWhiteSpace(PhoneText.Text) ? Visibility.Collapsed : Visibility.Visible;
        AddressRow.Visibility = string.IsNullOrWhiteSpace(AddressText.Text) ? Visibility.Collapsed : Visibility.Visible;
        var h = DateTime.Now.Hour;
        GreetingText.Text = Loc.T(h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening");
        VersionText.Text = "v" + (typeof(LoginWindow).Assembly.GetName().Version?.ToString(2) ?? "1.2");
        LanguageText.Text = Loc.IsUrdu ? "English" : "اردو";
        LogoImage.Source = AppHost.Session.Logo;
        LogoImage.Visibility = AppHost.Session.Logo == null ? Visibility.Collapsed : Visibility.Visible;
        try
        {
            var users = AppHost.Users.GetUsers();
            if (users.Count == 1 && users[0].MustChangePassword) FirstRunHint.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Ui.LogError(ex);
        }
        Loaded += (_, _) => UsernameBox.Focus();
    }

    private void SignIn_Click(object sender, RoutedEventArgs e)
    {
        ErrorBox.Visibility = Visibility.Collapsed;
        if (string.IsNullOrWhiteSpace(UsernameBox.Text))
        {
            ShowError("Enter your username.");
            UsernameBox.Focus();
            return;
        }
        if (_failures >= 5)
        {
            ShowError("Too many failed attempts. Wait a few seconds and try again.");
            _failures = 3;
            return;
        }
        var user = AppHost.Users.Login(UsernameBox.Text, PasswordBox.Password);
        if (user == null)
        {
            _failures++;
            ShowError("Incorrect username or password, or the account is disabled.");
            PasswordBox.Clear();
            PasswordBox.Focus();
            return;
        }
        if (user.MustChangePassword)
        {
            var dlg = new ChangePasswordWindow(user.Id, PasswordBox.Password, forced: true) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            user.MustChangePassword = false;
        }
        AppHost.Session.User = user;
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBox.Visibility = Visibility.Visible;
    }

    /// <summary>Switches between English and Urdu and restarts the program.</summary>
    private void Language_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var lang = Loc.IsUrdu ? "en" : "ur";
            AppHost.Settings.Save(null, new Dictionary<string, string> { [OfflinePos.Core.Data.SettingKeys.Language] = lang });
            ((App)Application.Current).Restart();
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
