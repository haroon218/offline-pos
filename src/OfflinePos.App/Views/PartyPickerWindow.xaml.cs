using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Views;

public partial class PartyPickerWindow : Window
{
    private readonly PartyType _type;
    private List<Party> _all = new();
    public Party? Selected { get; private set; }

    public PartyPickerWindow(PartyType type)
    {
        InitializeComponent();
        _type = type;
        Title = type == PartyType.Customer ? "Choose customer" : "Choose supplier";
        NewText.Text = type == PartyType.Customer ? "New customer" : "New supplier";
        Reload();
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void Reload()
    {
        _all = AppHost.Parties.GetParties(_type);
        Apply();
    }

    private void Apply()
    {
        var t = SearchBox.Text.Trim();
        var list = _all.Where(p => t.Length == 0 || p.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                                                 || (p.Phone?.Contains(t) ?? false)).ToList();
        Grid.ItemsSource = list;
        if (list.Count > 0) Grid.SelectedIndex = 0;
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => Apply();

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Choose(); e.Handled = true; }
        else if (e.Key is Key.Down or Key.Up && Grid.Items.Count > 0)
        {
            Grid.SelectedIndex = Math.Clamp(Grid.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Grid.Items.Count - 1);
            Grid.ScrollIntoView(Grid.SelectedItem);
            e.Handled = true;
        }
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Choose(); e.Handled = true; }
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Choose();
    private void Select_Click(object sender, RoutedEventArgs e) => Choose();

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var w = new PartyEditorWindow(_type, null, initialName: SearchBox.Text.Trim());
        if (Dialogs.ShowDialog(w) == true && w.Saved != null)
        {
            Selected = w.Saved;
            DialogResult = true;
        }
    }

    private void Choose()
    {
        if (Grid.SelectedItem is not Party p) return;
        Selected = p;
        DialogResult = true;
    }
}
