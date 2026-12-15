using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.ViewModels;

namespace OfflinePos.App.Views;

public partial class PosView : UserControl
{
    private PosViewModel? _vm;

    public PosView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) => FocusSearch();
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) FocusSearch(); };
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm != null)
        {
            _vm.FocusSearchRequested -= OnFocusSearch;
            _vm.FocusResultsRequested -= OnFocusResults;
        }
        _vm = DataContext as PosViewModel;
        if (_vm != null)
        {
            _vm.FocusSearchRequested += OnFocusSearch;
            _vm.FocusResultsRequested += OnFocusResults;
        }
    }

    private void OnFocusSearch(object? sender, EventArgs e) => FocusSearch();

    /// <summary>The bill panel takes about a third of the screen: narrower on small laptops, wider on big monitors.</summary>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var w = e.NewSize.Width;
        SideCol.Width = new GridLength(Math.Clamp(Math.Round(w * 0.3), 290, 440));
        var small = w < 1000;
        LeftPane.Margin = small ? new Thickness(14, 14, 12, 12) : new Thickness(24, 20, 20, 16);
        SidePane.Margin = small ? new Thickness(14, 14, 14, 12) : new Thickness(22, 20, 22, 16);
    }

    private void FocusSearch() =>
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible || Window.GetWindow(this)?.IsActive == false) return;
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
            SearchBox.CaretIndex = SearchBox.Text.Length;
        }, DispatcherPriority.Input);

    private void OnFocusResults(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            if (ResultsList.Items.Count == 0) return;
            ResultsList.SelectedIndex = Math.Max(0, ResultsList.SelectedIndex);
            ResultsList.UpdateLayout();
            if (ResultsList.ItemContainerGenerator.ContainerFromIndex(ResultsList.SelectedIndex) is ListBoxItem item) item.Focus();
            else ResultsList.Focus();
        }, DispatcherPriority.Input);

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm == null) return;
        switch (e.Key)
        {
            case Key.Enter:
                _vm.SubmitCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Down when _vm.IsSearchOpen:
                OnFocusResults(this, EventArgs.Empty);
                e.Handled = true;
                break;
            case Key.Escape when _vm.IsSearchOpen || SearchBox.Text.Length > 0:
                _vm.SearchText = "";
                _vm.CloseSearchCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Add or Key.OemPlus when SearchBox.Text.Length == 0:
                _vm.IncreaseCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Subtract or Key.OemMinus when SearchBox.Text.Length == 0:
                _vm.DecreaseCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Delete when SearchBox.Text.Length == 0:
                _vm.RemoveCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Up when !_vm.IsSearchOpen:
                MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Down when !_vm.IsSearchOpen:
                MoveSelection(1);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Clicking a bill line selects it but keeps the scanner going into the search box.</summary>
    private void Cart_MouseUp(object sender, MouseButtonEventArgs e) => FocusSearch();

    private void MoveSelection(int delta)
    {
        if (_vm == null || _vm.Lines.Count == 0) return;
        var idx = _vm.SelectedLine == null ? _vm.Lines.Count - 1 : _vm.Lines.IndexOf(_vm.SelectedLine) + delta;
        idx = Math.Clamp(idx, 0, _vm.Lines.Count - 1);
        _vm.SelectedLine = _vm.Lines[idx];
        CartGrid.ScrollIntoView(_vm.SelectedLine);
    }

    private void ResultsList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm == null) return;
        if (e.Key == Key.Enter)
        {
            _vm.PickResult(ResultsList.SelectedItem as Core.Domain.Item);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _vm.CloseSearchCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && ResultsList.SelectedIndex <= 0)
        {
            FocusSearch();
            e.Handled = true;
        }
    }

    private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e) =>
        _vm?.PickResult(ResultsList.SelectedItem as Core.Domain.Item);

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm == null) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        Action? action = key switch
        {
            Key.F2 => () => _vm.EditQtyCommand.Execute(null),
            Key.F3 => () => _vm.BrowseItemsCommand.Execute(null),
            Key.F4 => () => _vm.EditLineDiscountCommand.Execute(null),
            Key.F5 => () => _vm.EditBillDiscountCommand.Execute(null),
            Key.F6 => () => _vm.ChooseCustomerCommand.Execute(null),
            Key.F7 => () => _vm.HoldCommand.Execute(null),
            Key.F8 => () => _vm.RecallCommand.Execute(null),
            Key.F9 => () => _vm.ClearBillCommand.Execute(null),
            Key.F12 => () => _vm.PayCommand.Execute(null),
            _ => null
        };
        if (action == null) return;
        e.Handled = true;
        Ui.CommitEdits();
        action();
    }
}
