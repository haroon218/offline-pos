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
            // Staff tap their name instead of typing it (like a till); the password is still required.
            var active = users.Where(u => u.IsActive).OrderBy(u => u.FullName).ToList();
            if (active.Count is >= 2 and <= 8)
            {
                UsersList.ItemsSource = active.Select(u => new LoginUser(u.Username, FirstName(u.FullName, u.Username))).ToList();
                UsersPanel.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            Ui.LogError(ex);
        }
        Loaded += (_, _) => UsernameBox.Focus();

        UpdateClock();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += (_, _) => UpdateClock();
        timer.Start();
        Closed += (_, _) => timer.Stop();
        FitToScreen();
    }

    public sealed record LoginUser(string Username, string Name)
    {
        public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
    }

    private static string FirstName(string? full, string username)
    {
        var f = (full ?? "").Trim();
        return f.Length == 0 ? username : f.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString("hh:mm tt");
        DateText.Text = now.ToString("dddd, d MMMM yyyy");
    }

    /// <summary>Shrinks the sign-in window on small screens, keeping its shape.</summary>
    private void FitToScreen()
    {
        var wa = SystemParameters.WorkArea;
        var scale = Math.Min(1, Math.Min((wa.Width - 24) / Width, (wa.Height - 24) / Height));
        if (scale >= 1) return;
        Width *= scale;
        Height *= scale;
    }

    private void UserChip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string username) return;
        UsernameBox.Text = username;
        ErrorBox.Visibility = Visibility.Collapsed;
        PasswordBox.Clear();
        PasswordBox.Focus();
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
