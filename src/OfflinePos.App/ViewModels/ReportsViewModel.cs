using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.ViewModels;

public sealed record Choice(int Id, string Name);

public sealed partial class ReportsViewModel : ViewModelBase
{
    public IReadOnlyList<ReportInfo> Catalog { get; }
    public ObservableCollection<Choice> Categories { get; } = new();
    public ObservableCollection<Choice> Accounts { get; } = new();
    public ObservableCollection<UserChoice> Users { get; } = new();
    /// <summary>Shelf choices for the count sheet: "" = every shelf, then each shelf, then "Not placed".</summary>
    public ObservableCollection<Choice> ShelfChoices { get; } = new();
    private readonly List<string> _shelfKeys = new();
    [ObservableProperty] private Choice? _shelf;
    [ObservableProperty] private UserChoice? _user;

    [ObservableProperty] private ReportInfo? _selected;
    [ObservableProperty] private DateTime _from = DateTime.Today;
    [ObservableProperty] private DateTime _to = DateTime.Today;
    [ObservableProperty] private Choice? _category;
    [ObservableProperty] private Choice? _account;
    [ObservableProperty] private int _days = 60;
    [ObservableProperty] private Item? _item;
    [ObservableProperty] private Party? _party;
    [ObservableProperty] private ReportResult? _result;

    public ReportsViewModel()
    {
        // Profit reports need cost visibility; everything else follows ViewReports.
        var canProfit = Session.Can(Permission.ViewCostAndProfit);
        Catalog = ReportCatalog.All.Where(r => canProfit || r.Kind is not (ReportKind.ProfitAndLoss or ReportKind.ItemSales or ReportKind.CategorySales)).ToList();
        Selected = Catalog.FirstOrDefault();
    }

    public override void OnActivated()
    {
        var cat = Category?.Id ?? 0;
        Categories.Clear();
        Categories.Add(new Choice(0, "All categories"));
        foreach (var c in AppHost.Catalog.GetCategories(includeInactive: true)) Categories.Add(new Choice(c.Id, c.Name));
        Category = Categories.FirstOrDefault(c => c.Id == cat) ?? Categories[0];
        var acc = Account?.Id;
        Accounts.Clear();
        foreach (var a in AppHost.Accounts.GetAccounts(includeInactive: true)) Accounts.Add(new Choice(a.Id, a.Name));
        Account = Accounts.FirstOrDefault(a => a.Id == acc) ?? Accounts.FirstOrDefault();
        var shelfKey = Shelf != null && Shelf.Id < _shelfKeys.Count ? _shelfKeys[Shelf.Id] : "";
        ShelfChoices.Clear();
        _shelfKeys.Clear();
        void AddShelf(string key, string name) { ShelfChoices.Add(new Choice(_shelfKeys.Count, name)); _shelfKeys.Add(key); }
        AddShelf("", "All shelves");
        foreach (var sh in AppHost.Catalog.GetShelves()) AddShelf(sh.IsUnplaced ? ReportService.NotPlaced : sh.Shelf, sh.Title);
        Shelf = ShelfChoices.FirstOrDefault(c => _shelfKeys[c.Id] == shelfKey) ?? ShelfChoices[0];
        var uid = User?.Id;
        Users.Clear();
        foreach (var u in UserChoice.Build()) Users.Add(u);
        User = Users.FirstOrDefault(u => u.Id == uid) ?? Users.FirstOrDefault();
    }

    partial void OnSelectedChanged(ReportInfo? value) => Result = null;

    public string ItemText => Item == null ? "Choose item…" : $"{Item.Name} ({Item.Code})";
    public string PartyText => Party == null ? "Choose customer or supplier…" : Party.Name;
    partial void OnItemChanged(Item? value) => OnPropertyChanged(nameof(ItemText));
    partial void OnPartyChanged(Party? value) => OnPropertyChanged(nameof(PartyText));

    [RelayCommand]
    private void Preset(string key)
    {
        var t = DateTime.Today;
        (From, To) = key switch
        {
            "today" => (t, t),
            "yesterday" => (t.AddDays(-1), t.AddDays(-1)),
            "week" => (t.AddDays(-(((int)t.DayOfWeek + 6) % 7)), t),
            "month" => (new DateTime(t.Year, t.Month, 1), t),
            "lastmonth" => (new DateTime(t.Year, t.Month, 1).AddMonths(-1), new DateTime(t.Year, t.Month, 1).AddDays(-1)),
            "year" => (new DateTime(t.Year, 1, 1), t),
            _ => (From, To)
        };
    }

    [RelayCommand]
    private void ChooseItem()
    {
        var w = new ItemPickerWindow(includeInactive: true);
        if (Dialogs.ShowDialog(w) == true) Item = w.Selected;
    }

    [RelayCommand]
    private void ChooseParty(string type)
    {
        var w = new PartyPickerWindow(type == "supplier" ? PartyType.Supplier : PartyType.Customer);
        if (Dialogs.ShowDialog(w) == true) Party = w.Selected;
    }

    [RelayCommand]
    private async Task Run()
    {
        if (Selected == null) return;
        var info = Selected;
        if (info.NeedsItem && Item == null) { Dialogs.Error("Choose an item."); return; }
        if (info.NeedsParty && Party == null) { Dialogs.Error("Choose a customer or supplier."); return; }
        if (info.NeedsAccount && Account == null) { Dialogs.Error("Choose an account."); return; }
        if (info.UsesDateRange && !info.SingleDate && From > To) { Dialogs.Error("'From' date is after 'To' date."); return; }
        var p = new ReportParameters
        {
            Kind = info.Kind,
            From = From.Date,
            To = info.SingleDate ? From.Date : To.Date,
            CategoryId = info.UsesCategory && Category is { Id: > 0 } ? Category.Id : null,
            ItemId = Item?.Id,
            AccountId = Account?.Id,
            PartyId = Party?.Id,
            UserId = info.UsesUser ? User?.Id : null,
            Days = Math.Max(1, Days),
            Shelf = info.UsesShelf && Shelf != null && Shelf.Id > 0 ? _shelfKeys[Shelf.Id] : null
        };
        var actor = Session.Actor;
        Result = await RunBusyAsync(() => AppHost.Reports.Run(actor, p));
    }

    [RelayCommand]
    private void Print()
    {
        if (Result != null) ReportActions.Print(Result);
    }

    [RelayCommand]
    private void Pdf()
    {
        if (Result != null) ReportActions.Pdf(Result);
    }

    [RelayCommand]
    private void Export()
    {
        if (Result != null) ReportActions.Export(Result);
    }

    [RelayCommand]
    private void PopOut()
    {
        if (Result == null) return;
        new ReportWindow(Result) { Owner = Ui.ActiveWindow }.Show();
    }
}
