using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.ViewModels;

public sealed record ExpenseCategoryTotal(string Name, decimal Amount, double Share);

public sealed partial class ExpensesViewModel : ViewModelBase
{
    [ObservableProperty] private DateTime _from = DateTime.Today;
    [ObservableProperty] private DateTime _to = DateTime.Today;
    [ObservableProperty] private ExpenseCategory? _categoryFilter;
    [ObservableProperty] private Expense? _selected;
    [ObservableProperty] private decimal _total;

    public ObservableCollection<Expense> Expenses { get; } = new();
    public ObservableCollection<ExpenseCategory> CategoryFilters { get; } = new();
    public ObservableCollection<ExpenseCategory> Categories { get; } = new();
    public ObservableCollection<ExpenseCategoryTotal> ByCategory { get; } = new();
    public bool CanDelete => Session.Can(Permission.ManageSettings);
    /// <summary>Managers add expense categories; a cashier only records expenses (from cash) and sees their own.</summary>
    public bool CanManageCategories => Session.Can(Permission.ManageExpenses);
    public string Subtitle => CanManageCategories ? "Rent, salaries, bills and other running costs." : "Tea, transport and other small costs paid from the cash drawer. You see the ones you added.";

    public override void OnActivated()
    {
        LoadCategories();
        Load();
    }

    private bool _reloading;
    partial void OnCategoryFilterChanged(ExpenseCategory? value)
    {
        if (!_reloading && value != null) Load();
    }

    private void LoadCategories()
    {
        var keep = CategoryFilter?.Id ?? 0;
        _reloading = true;
        var all = AppHost.Expenses.GetCategories(includeInactive: true);
        Categories.Clear();
        foreach (var c in all) Categories.Add(c);
        CategoryFilters.Clear();
        CategoryFilters.Add(new ExpenseCategory { Id = 0, Name = "All categories" });
        foreach (var c in all) CategoryFilters.Add(c);
        _reloading = true;
        CategoryFilter = CategoryFilters.FirstOrDefault(c => c.Id == keep) ?? CategoryFilters[0];
        _reloading = false;
    }

    [RelayCommand]
    private void Load() => Try(() =>
    {
        var cat = CategoryFilter is { Id: > 0 } c ? c.Id : (int?)null;
        Expenses.Clear();
        foreach (var e in AppHost.Expenses.GetExpenses(From, To, cat, CanManageCategories ? null : Session.Actor.UserId)) Expenses.Add(e);
        Total = Expenses.Sum(e => e.Amount);
        ByCategory.Clear();
        foreach (var g in Expenses.GroupBy(e => e.Category?.Name ?? "").Select(g => (Name: g.Key, Amount: g.Sum(e => e.Amount))).OrderByDescending(g => g.Amount))
            ByCategory.Add(new ExpenseCategoryTotal(g.Name, g.Amount, Total == 0 ? 0 : (double)(g.Amount / Total)));
    });

    [RelayCommand]
    private void Today()
    {
        From = To = DateTime.Today;
        Load();
    }

    [RelayCommand]
    private void Add()
    {
        var cats = AppHost.Expenses.GetCategories();
        var accounts = AppHost.Accounts.GetAccounts();
        bool cashOnly = !Session.Can(Permission.ManageAccounts);
        if (cashOnly) accounts = accounts.Where(a => a.IsSystem).ToList();
        var f = new FormWindow("Add expense", cashOnly
            ? "Paid now from the cash drawer. It is taken off the expected cash of your shift and shown in Profit & Loss."
            : "Paid today from the selected account. It is deducted from that account's balance and shown in Profit & Loss.");
        var amount = f.Number("Amount", null, big: true);
        var cat = f.Combo("Category", cats, c => c.Name);
        var acc = f.Combo("Paid from", accounts, a => cashOnly ? a.Name : $"{a.Name}  ({a.Balance:N2})", accounts.FirstOrDefault(a => a.IsSystem));
        var desc = f.Text("Description", maxLength: 250);
        if (f.Show(() =>
            {
                var amt = Ui.ParseDecimal(amount.Text, "Amount");
                var c = FormWindow.Selected<ExpenseCategory>(cat) ?? throw new BusinessException("Choose a category.");
                var a = FormWindow.Selected<PaymentAccount>(acc) ?? throw new BusinessException("Choose an account.");
                if (cashOnly && amt > a.Balance) throw new BusinessException($"There is not enough cash in the drawer for {Ui.Money(amt)}.");
                if (amt > a.Balance && !Dialogs.Confirm($"{a.Name} has only {Ui.Money(a.Balance)}. Record this expense anyway? The balance will go negative."))
                    throw new OperationCanceledException();
                AppHost.Expenses.AddExpense(Session.Actor, c.Id, a.Id, amt, desc.Text);
                CashDrawer.ForCash(a.Id, amt);
            }))
            Load();
    }

    [RelayCommand]
    private void Delete(Expense? e)
    {
        e ??= Selected;
        if (e == null) return;
        if (!Dialogs.Confirm($"Delete {e.ExpenseNo} ({Ui.Money(e.Amount)})? The amount goes back to {e.Account?.Name}.", "Delete expense", "Delete", "Keep")) return;
        if (Try(() => AppHost.Expenses.DeleteExpense(Session.Actor, e.Id))) Load();
    }

    [RelayCommand]
    private void NewCategory()
    {
        var name = Dialogs.PromptText("New expense category", "Name");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Try(() => AppHost.Expenses.SaveCategory(Session.Actor, new ExpenseCategory { Name = name, IsActive = true })))
            LoadCategories();
    }
}
