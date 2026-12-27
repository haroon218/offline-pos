using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OfflinePos.Core.Common;

namespace OfflinePos.App.Infrastructure;

/// <summary>Styled message boxes and simple prompts, built in code so they always match the theme.</summary>
public static class Dialogs
{
    /// <summary>Self-test mode: messages are recorded instead of shown, so nothing blocks.</summary>
    public static bool Headless { get; set; }
    public static List<string> HeadlessLog { get; } = new();

    private enum Kind { Info, Success, Warning, Error, Question }

    public static void Info(string message, string title = "Information") => Show(Kind.Info, title, message, false);
    public static void Success(string message, string title = "Done") => Show(Kind.Success, title, message, false);
    public static void Warning(string message, string title = "Warning") => Show(Kind.Warning, title, message, false);
    public static void Error(string message, string title = "Cannot continue") => Show(Kind.Error, title, message, false);
    public static bool Confirm(string message, string title = "Please confirm", string yes = "Yes", string no = "No") =>
        Show(Kind.Question, title, message, true, yes, no);

    /// <summary>
    /// Asks a question with several answers. Returns the index of the chosen option (the first option is the
    /// highlighted default), or null when cancelled.
    /// </summary>
    public static int? Choose(string title, string message, string cancel, params string[] options)
    {
        if (Headless)
        {
            HeadlessLog.Add($"Question: {title}: {message}");
            return null;
        }
        int? result = null;
        var win = NewWindow(title, 520);
        var root = new StackPanel { Margin = new Thickness(24) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var icon = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = B("Brush.InfoSoft"), Margin = new Thickness(0, 0, 14, 0),
            Child = new TextBlock
            {
                Text = "\uE9CE", FontFamily = (FontFamily)Application.Current.FindResource("Font.Icon"), FontSize = 18,
                Foreground = B("Brush.Info"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Text.H2"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(head);
        root.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = B("Brush.Text"), LineHeight = 20, Margin = new Thickness(54, 0, 0, 18) });
        Button? first = null;
        for (int i = 0; i < options.Length; i++)
        {
            var index = i;
            var b = new Button
            {
                Content = new TextBlock { Text = options[i], TextWrapping = TextWrapping.Wrap },
                Style = (Style)Application.Current.FindResource(i == 0 ? "Btn.Primary" : "Btn"),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(54, 0, 0, 8), MinHeight = 40, Padding = new Thickness(14, 6, 14, 6)
            };
            b.Click += (_, _) => { result = index; win.Close(); };
            root.Children.Add(b);
            first ??= b;
        }
        var cancelBtn = new Button { Content = cancel, Style = (Style)Application.Current.FindResource("Btn.Ghost"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 90, Margin = new Thickness(0, 6, 0, 0) };
        cancelBtn.Click += (_, _) => win.Close();
        root.Children.Add(cancelBtn);
        win.Content = root;
        win.Loaded += (_, _) => first?.Focus();
        win.ShowDialog();
        return result;
    }

    public static void Exception(Exception ex)
    {
        if (ex is OperationCanceledException) return; // user backed out of a confirmation
        if (ex is BusinessException be)
        {
            Error(be.Message);
            return;
        }
        Ui.LogError(ex);
        Error("Something went wrong and the action was not completed. Nothing was saved partially.\n\n" + ex.Message +
              "\n\nDetails were written to the error log.", "Unexpected error");
    }

    private static Brush B(string key) => (Brush)Application.Current.FindResource(key);

    private static bool Show(Kind kind, string title, string message, bool question, string yes = "OK", string no = "Cancel")
    {
        if (Headless)
        {
            HeadlessLog.Add($"{kind}: {title}: {message}");
            return false;
        }
        var (glyph, fg, bg) = kind switch
        {
            Kind.Success => ("", "Brush.Success", "Brush.SuccessSoft"),
            Kind.Warning => ("", "Brush.Warning", "Brush.WarningSoft"),
            Kind.Error => ("", "Brush.Danger", "Brush.DangerSoft"),
            Kind.Question => ("", "Brush.Info", "Brush.InfoSoft"),
            _ => ("", "Brush.Info", "Brush.InfoSoft")
        };
        var win = NewWindow(title, 440);
        var root = new StackPanel { Margin = new Thickness(24) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var icon = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = B(bg), Margin = new Thickness(0, 0, 14, 0),
            Child = new TextBlock
            {
                Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("Font.Icon"), FontSize = 18,
                Foreground = B(fg), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        head.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Text.H2"), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(head);
        root.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = B("Brush.Text"), LineHeight = 20, Margin = new Thickness(54, 0, 0, 22) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bool result = false;
        if (question)
        {
            var noBtn = new Button { Content = no, Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
            noBtn.Click += (_, _) => win.Close();
            buttons.Children.Add(noBtn);
        }
        var ok = new Button { Content = yes, Style = (Style)Application.Current.FindResource(kind == Kind.Error ? "Btn.Dark" : "Btn.Primary"), IsDefault = true, MinWidth = 90 };
        if (!question) ok.IsCancel = true;
        ok.Click += (_, _) => { result = true; win.Close(); };
        buttons.Children.Add(ok);
        root.Children.Add(buttons);
        win.Content = root;
        win.Loaded += (_, _) => ok.Focus();
        win.ShowDialog();
        return result;
    }

    /// <summary>Asks for a number. Returns null when cancelled.</summary>
    public static decimal? PromptNumber(string title, string label, decimal? initial = null, string? hint = null)
    {
        if (Headless) return null;
        decimal? value = null;
        var win = NewWindow(title, 400);
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Text.H2"), Margin = new Thickness(0, 0, 0, 14) });
        root.Children.Add(new TextBlock { Text = label, Style = (Style)Application.Current.FindResource("Text.Label") });
        var box = new TextBox { Text = initial?.ToString("0.###") ?? "", Style = (Style)Application.Current.FindResource("Input.Number"), FontSize = 18, MinHeight = 44 };
        FocusBehavior.SetSelectAll(box, true);
        root.Children.Add(box);
        if (hint != null) root.Children.Add(new TextBlock { Text = hint, Style = (Style)Application.Current.FindResource("Text.Muted"), Margin = new Thickness(0, 8, 0, 0) });
        var err = new TextBlock { Foreground = B("Brush.Danger"), Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        root.Children.Add(err);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button { Content = "OK", Style = (Style)Application.Current.FindResource("Btn.Primary"), IsDefault = true, MinWidth = 90 };
        ok.Click += (_, _) =>
        {
            if (Ui.TryParseDecimal(box.Text, out var v) && !string.IsNullOrWhiteSpace(box.Text))
            {
                value = v;
                win.Close();
            }
            else
            {
                err.Text = "Enter a valid number.";
                err.Visibility = Visibility.Visible;
            }
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);
        win.Content = root;
        win.Loaded += (_, _) => { box.Focus(); Keyboard.Focus(box); };
        win.ShowDialog();
        return value;
    }

    /// <summary>Asks for a line of text. Returns null when cancelled.</summary>
    public static string? PromptText(string title, string label, string initial = "")
    {
        if (Headless) return null;
        string? value = null;
        var win = NewWindow(title, 420);
        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("Text.H2"), Margin = new Thickness(0, 0, 0, 14) });
        root.Children.Add(new TextBlock { Text = label, Style = (Style)Application.Current.FindResource("Text.Label") });
        var box = new TextBox { Text = initial };
        root.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button { Content = "OK", Style = (Style)Application.Current.FindResource("Btn.Primary"), IsDefault = true, MinWidth = 90 };
        ok.Click += (_, _) => { value = box.Text; win.Close(); };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);
        win.Content = root;
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.ShowDialog();
        return value;
    }

    public static Window NewWindow(string title, double width)
    {
        var win = new Window
        {
            Title = title, Width = width, Style = (Style)Application.Current.FindResource("Window.Dialog"),
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        var owner = Ui.ActiveWindow;
        if (owner != null && owner.IsVisible)
        {
            win.Owner = owner;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        return win;
    }

    /// <summary>Shows a dialog window owned by the active window.</summary>
    public static bool? ShowDialog(Window window)
    {
        var owner = Ui.ActiveWindow;
        if (owner != null && owner != window && owner.IsVisible) window.Owner = owner;
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return window.ShowDialog();
    }
}
