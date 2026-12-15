using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class MainWindow : Window
{
    public bool SigningOut { get; set; }

    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    /// <summary>True on narrow screens: the sidebar shows icons only.</summary>
    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
        SizeChanged += (_, _) => Relayout();
        Loaded += (_, _) => Relayout();
    }

    /// <summary>Fits the app to the screen: narrow sidebar on small laptops, and the page zoomed to fit (or larger on big monitors).</summary>
    public void Relayout()
    {
        if (Content is not FrameworkElement root || root.ActualWidth <= 0) return;
        double w = root.ActualWidth, h = root.ActualHeight;
        var zoomSetting = AppHost.Session.Setting(Core.Data.SettingKeys.UiZoom);
        IsCompact = w < 1240 || (UiScale.Fixed(zoomSetting) is double z && w / z < 1240);
        SideColumn.Width = new GridLength(IsCompact ? 72 : 236);
        BrandText.Visibility = IsCompact ? Visibility.Collapsed : Visibility.Visible;
        BrandRow.Margin = IsCompact ? new Thickness(14, 16, 14, 12) : new Thickness(18, 16, 14, 12);
        UserCard.Visibility = IsCompact ? Visibility.Collapsed : Visibility.Visible;
        UserCardCompact.Visibility = IsCompact ? Visibility.Visible : Visibility.Collapsed;

        var scale = UiScale.For(w - SideColumn.Width.Value, h, zoomSetting);
        var zoomed = Math.Abs(scale - 1) >= 0.01;
        PageHost.LayoutTransform = zoomed ? new ScaleTransform(scale, scale) : Transform.Identity;
        // Pixel-snapped text looks blurry when zoomed; let WPF lay text out for the zoomed size.
        TextOptions.SetTextFormattingMode(PageHost, zoomed ? TextFormattingMode.Ideal : TextFormattingMode.Display);
        UiScale.Current = scale;
        // Dialogs follow when the screen is small, so they fit without scrolling.
        var d = Math.Min(1, scale);
        var t = new ScaleTransform(d, d);
        t.Freeze();
        Application.Current.Resources["Dialog.Scale"] = t;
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
