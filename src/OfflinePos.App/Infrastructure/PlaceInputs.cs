using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// Wires the three place boxes (shelf, row, cabin) of a form: the shelf list comes from the shop layout
/// (Items &amp; Stock → Shelves) and places already used; choosing a shelf fills its rows and cabins. The boxes
/// stay editable, so a new place can still be typed. Clicking a box opens its list.
/// </summary>
public sealed class PlaceInputs
{
    private readonly ComboBox _shelf, _row, _cabin;
    private string? _loadedFor;
    public event Action? Changed;

    public bool HasLayout { get; private set; }

    public PlaceInputs(ComboBox shelf, ComboBox row, ComboBox cabin)
    {
        _shelf = shelf;
        _row = row;
        _cabin = cabin;
        foreach (var cb in new[] { shelf, row, cabin })
        {
            cb.IsEditable = true;
            cb.IsTextSearchEnabled = false;
            cb.MaxDropDownHeight = 260;
            cb.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => OnText(cb)));
            cb.SelectionChanged += (_, _) => cb.Dispatcher.BeginInvoke(() => OnText(cb));
            // A click in the text part opens the list too (the arrow alone is a small target).
            cb.PreviewMouseLeftButtonUp += (_, _) => { if (!cb.IsDropDownOpen && cb.Items.Count > 0) cb.IsDropDownOpen = true; };
            cb.GotKeyboardFocus += (_, e) =>
            {
                if (e.NewFocus is TextBox tb && Keyboard.IsKeyDown(Key.Tab)) tb.SelectAll();
            };
        }
        var (shelves, _, _) = AppHost.Catalog.GetLocationParts();
        HasLayout = shelves.Count > 0;
        Keep(_shelf, () => _shelf.ItemsSource = shelves);
        LoadFor(null);
    }

    public void Set(string? shelf, string? row, string? cabin)
    {
        _shelf.Text = shelf ?? "";
        LoadFor(shelf);
        _row.Text = row ?? "";
        _cabin.Text = cabin ?? "";
    }

    public string Shelf => _shelf.Text;
    public string Row => _row.Text;
    public string Cabin => _cabin.Text;

    private void OnText(ComboBox cb)
    {
        if (cb == _shelf) LoadFor(_shelf.Text);
        Changed?.Invoke();
    }

    /// <summary>Rows and cabins of the chosen shelf (or of every shelf while none is chosen).</summary>
    private void LoadFor(string? shelf)
    {
        var key = string.IsNullOrWhiteSpace(shelf) ? "" : shelf.Trim().ToUpperInvariant();
        if (_loadedFor == key) return;
        _loadedFor = key;
        var (_, rows, cabins) = AppHost.Catalog.GetLocationParts(key.Length == 0 ? null : shelf);
        Keep(_row, () => _row.ItemsSource = rows);
        Keep(_cabin, () => _cabin.ItemsSource = cabins);
    }

    /// <summary>Changing the list of an editable box must not wipe what was typed in it.</summary>
    private static void Keep(ComboBox cb, Action change)
    {
        var text = cb.Text;
        change();
        if (cb.Text != text) cb.Text = text;
    }
}
