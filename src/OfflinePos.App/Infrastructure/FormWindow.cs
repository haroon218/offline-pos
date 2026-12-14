using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// Small themed form built in code: add fields, then <see cref="Show"/>. The save callback may throw a
/// BusinessException; the message is shown and the form stays open so the user can correct it.
/// </summary>
public sealed class FormWindow
{
    private readonly Window _win;
    private readonly StackPanel _fields = new();
    private readonly string _saveText;
    private FrameworkElement? _first;

    public FormWindow(string title, string? subtitle = null, double width = 460, string saveText = "Save")
    {
        _win = Dialogs.NewWindow(title, width);
        _saveText = saveText;
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(new TextBlock { Text = title, Style = S("Text.H2") });
        if (subtitle != null)
            head.Children.Add(new TextBlock { Text = subtitle, Style = S("Text.Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        _fields.Children.Add(head);
    }

    private static Style S(string key) => (Style)Application.Current.FindResource(key);

    private void Label(string text) =>
        _fields.Children.Add(new TextBlock { Text = text.ToUpperInvariant(), Style = S("Text.Label"), Margin = new Thickness(0, 12, 0, 5) });

    private T Track<T>(T el) where T : FrameworkElement
    {
        _first ??= el;
        _fields.Children.Add(el);
        return el;
    }

    public TextBox Text(string label, string value = "", int maxLength = 200)
    {
        Label(label);
        return Track(new TextBox { Text = value, MaxLength = maxLength });
    }

    public PasswordBox Password(string label)
    {
        Label(label);
        return Track(new PasswordBox());
    }

    public TextBox Number(string label, decimal? value = null, bool big = false)
    {
        Label(label);
        var box = new TextBox { Text = value?.ToString("0.##") ?? "", Style = S("Input.Number") };
        if (big) { box.FontSize = 18; box.MinHeight = 44; }
        FocusBehavior.SetSelectAll(box, true);
        return Track(box);
    }

    public ComboBox Combo<T>(string label, IEnumerable<T> items, Func<T, string> display, T? selected = default)
    {
        Label(label);
        var list = items.ToList();
        var box = new ComboBox
        {
            ItemsSource = list.Select(i => new KeyValuePair<T, string>(i, display(i))).ToList(),
            DisplayMemberPath = "Value",
            SelectedIndex = list.Count == 0 ? -1 : Math.Max(0, selected == null ? 0 : list.FindIndex(i => Equals(i, selected)))
        };
        return Track(box);
    }

    public static T? Selected<T>(ComboBox box) =>
        box.SelectedItem is KeyValuePair<T, string> kv ? kv.Key : default;

    public CheckBox Check(string content, bool value)
    {
        var c = new CheckBox { Content = content, IsChecked = value, Margin = new Thickness(0, 14, 0, 0) };
        _fields.Children.Add(c);
        return c;
    }

    public TextBlock Note(string text)
    {
        var t = new TextBlock { Text = text, Style = S("Text.Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        _fields.Children.Add(t);
        return t;
    }

    /// <summary>Shows the form. Returns true when <paramref name="save"/> completed without error.</summary>
    public bool Show(Action save)
    {
        bool ok = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = S("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var saveBtn = new Button { Content = _saveText, Style = S("Btn.Primary"), IsDefault = true, MinWidth = 110 };
        saveBtn.Click += (_, _) =>
        {
            try
            {
                save();
                ok = true;
                _win.Close();
            }
            catch (Exception ex)
            {
                Dialogs.Exception(ex);
            }
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(saveBtn);
        _fields.Children.Add(buttons);
        _fields.Margin = new Thickness(26);
        _win.Content = _fields;
        _win.Loaded += (_, _) =>
        {
            if (_first == null) return;
            _first.Focus();
            Keyboard.Focus(_first);
        };
        _win.ShowDialog();
        return ok;
    }
}
