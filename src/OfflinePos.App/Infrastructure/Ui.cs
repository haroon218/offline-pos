using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using OfflinePos.Core.Common;

namespace OfflinePos.App.Infrastructure;

public static class Ui
{
    /// <summary>Pushes the text of the focused box into its binding (keyboard shortcuts do not move focus).</summary>
    public static void CommitEdits()
    {
        if (Keyboard.FocusedElement is TextBox tb)
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        else if (Keyboard.FocusedElement is ComboBox cb && cb.IsEditable)
            cb.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
    }

    public static Window? ActiveWindow =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public static string Money(decimal v) => $"{AppHost.Session.Currency} {v:N2}";

    public static string Qty(decimal v) => v.ToString("0.###", CultureInfo.CurrentCulture);

    /// <summary>Parses user input. Accepts empty as zero, commas and the currency symbol.</summary>
    public static bool TryParseDecimal(string? text, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var t = text.Replace(AppHost.Session.Currency, "", StringComparison.OrdinalIgnoreCase).Replace(",", "").Trim();
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
               || decimal.TryParse(t, NumberStyles.Number, CultureInfo.CurrentCulture, out value);
    }

    public static decimal ParseDecimal(string? text, string field)
    {
        if (!TryParseDecimal(text, out var v)) throw new BusinessException($"{field}: \"{text}\" is not a valid number.");
        return v;
    }

    public static void LogError(Exception ex)
    {
        try
        {
            var dir = Path.Combine(AppHost.DataFolder.Length > 0 ? AppHost.DataFolder :
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfflinePOS"), "Logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, $"error-{DateTime.Now:yyyyMMdd}.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never crash the app.
        }
    }

    public static T? FindChild<T>(DependencyObject parent, string? name = null) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t && (name == null || t.Name == name)) return t;
            var found = FindChild<T>(child, name);
            if (found != null) return found;
        }
        return null;
    }
}

/// <summary>Selects all text when a text box receives focus (set FocusBehavior.SelectAll="True").</summary>
public static class FocusBehavior
{
    public static readonly DependencyProperty SelectAllProperty =
        DependencyProperty.RegisterAttached("SelectAll", typeof(bool), typeof(FocusBehavior), new PropertyMetadata(false, OnSelectAllChanged));

    public static bool GetSelectAll(DependencyObject d) => (bool)d.GetValue(SelectAllProperty);
    public static void SetSelectAll(DependencyObject d, bool v) => d.SetValue(SelectAllProperty, v);

    private static void OnSelectAllChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        if ((bool)e.NewValue)
        {
            tb.GotKeyboardFocus += SelectAll;
            tb.PreviewMouseLeftButtonDown += IgnoreMouse;
        }
        else
        {
            tb.GotKeyboardFocus -= SelectAll;
            tb.PreviewMouseLeftButtonDown -= IgnoreMouse;
        }
    }

    private static void SelectAll(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

    private static void IgnoreMouse(object sender, MouseButtonEventArgs e)
    {
        var tb = (TextBox)sender;
        if (tb.IsKeyboardFocusWithin) return;
        e.Handled = true;
        tb.Focus();
    }

    /// <summary>Focuses the element when it is loaded (FocusBehavior.FocusOnLoad="True").</summary>
    public static readonly DependencyProperty FocusOnLoadProperty =
        DependencyProperty.RegisterAttached("FocusOnLoad", typeof(bool), typeof(FocusBehavior), new PropertyMetadata(false, OnFocusOnLoad));

    public static bool GetFocusOnLoad(DependencyObject d) => (bool)d.GetValue(FocusOnLoadProperty);
    public static void SetFocusOnLoad(DependencyObject d, bool v) => d.SetValue(FocusOnLoadProperty, v);

    private static void OnFocusOnLoad(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement fe && (bool)e.NewValue)
            fe.Loaded += (_, _) => fe.Dispatcher.BeginInvoke(() => { fe.Focus(); Keyboard.Focus(fe as IInputElement); },
                System.Windows.Threading.DispatcherPriority.Input);
    }
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b ? !b : value;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is bool b ? !b : value;
}

/// <summary>Visible when the value is not null / not empty / true / non-zero. Use ConverterParameter=Invert to flip.</summary>
public sealed class HasValueToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool has = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            int i => i != 0,
            decimal d => d != 0,
            System.Collections.ICollection c => c.Count > 0,
            _ => true
        };
        if (parameter as string == "Invert") has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Negative numbers → danger brush, otherwise the default text brush.</summary>
public sealed class SignToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is decimal d && d < 0 ? "Brush.Danger" : parameter as string == "Positive" && value is decimal p && p > 0 ? "Brush.Success" : "Brush.Text";
        return Application.Current.FindResource(key);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class MoneyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is decimal d ? Ui.Money(d) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
