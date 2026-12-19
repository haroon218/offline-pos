using System.Windows;
using System.Windows.Threading;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;

namespace OfflinePos.App;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        WheelScroll.Install();
        WindowBehavior.RegisterGlobalHandlers();
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is not Exception ex) return;
            Ui.LogError(ex);
            if (SmokeTest.Active)
            {
                SmokeTest.Record(ex);
                SmokeTest.Finish();
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) => { Ui.LogError(args.Exception); args.SetObserved(); };

        var smoke = SmokeTest.Setup(e.Args);
        _singleInstance = new Mutex(true, smoke ? @"Local\OfflinePOS-Smoke-" + Environment.ProcessId : @"Local\OfflinePOS-SingleInstance", out bool created);
        if (!created)
        {
            MessageBox.Show("Offline POS is already running.", "Offline POS", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        try
        {
            AppHost.Initialize(SmokeTest.DataFolder);
        }
        catch (Exception ex)
        {
            Ui.LogError(ex);
            if (SmokeTest.Active) { SmokeTest.Record(ex); SmokeTest.Finish(); }
            else MessageBox.Show("The database could not be opened.\n\n" + ex.Message, "Offline POS", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(SmokeTest.Active ? 1 : 0);
            return;
        }

        if (SmokeTest.Active) SmokeTest.AfterDatabase();

        try
        {
            Loc.Load(SmokeTest.Language ?? AppHost.Session.Setting(OfflinePos.Core.Data.SettingKeys.Language));
        }
        catch (Exception ex)
        {
            // A language problem must never stop the shop: carry on in English.
            Ui.LogError(ex);
            if (SmokeTest.Active) SmokeTest.Record(ex);
            try { Loc.Load("en"); } catch { }
        }

        try
        {
            AppHost.Backup.AutoBackupIfDue();
        }
        catch (Exception ex)
        {
            Ui.LogError(ex);
        }

        ShowLogin();
    }

    public void ShowLogin()
    {
        var login = new LoginWindow();
        MainWindow = login;
        if (login.ShowDialog() != true || AppHost.Session.User == null)
        {
            Shutdown();
            return;
        }
        try
        {
            AppHost.Session.RefreshShift();
            var main = new MainWindow();
            MainWindow = main;
            main.Show();
        }
        catch (Exception ex)
        {
            // Never disappear silently: say what failed and where the details are.
            Ui.LogError(ex);
            if (SmokeTest.Active) SmokeTest.Record(ex);
            else MessageBox.Show("The main window could not be opened.\n\n" + ex.GetBaseException().Message +
                                 "\n\nDetails were saved in:\n" + System.IO.Path.Combine(AppHost.DataFolder, "Logs"),
                                 "Offline POS", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(2);
        }
    }

    /// <summary>Sign out: closes the main window and shows the login again.</summary>
    public void SignOut()
    {
        var old = MainWindow;
        if (old is MainWindow mw) mw.SigningOut = true;
        AppHost.Session.User = null;
        old?.Hide();
        ShowLogin();
        old?.Close();
    }

    /// <summary>Restarts the program (used after restoring a backup).</summary>
    public void Restart()
    {
        _restarting = true;
        if (MainWindow is MainWindow mw) mw.SigningOut = true;
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        _singleInstance = null;
        var exe = Environment.ProcessPath;
        if (exe != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
        Shutdown();
    }

    private bool _restarting;

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (AppHost.Db != null && !_restarting) AppHost.Backup.BackupNow("exit");
        }
        catch (Exception ex)
        {
            Ui.LogError(ex);
        }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Ui.LogError(e.Exception);
        e.Handled = true;
        if (SmokeTest.Active)
        {
            SmokeTest.Record(e.Exception);
            return;
        }
        try
        {
            Dialogs.Exception(e.Exception);
        }
        catch
        {
            MessageBox.Show(e.Exception.Message, "Offline POS", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
