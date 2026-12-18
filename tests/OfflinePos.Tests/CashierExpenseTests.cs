using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using Xunit;

namespace OfflinePos.Tests;

/// <summary>A cashier records small expenses from the cash drawer; categories and bank accounts stay with the manager.</summary>
public class CashierExpenseTests
{
    [Fact]
    public void Cashier_adds_expense_from_cash_and_it_comes_off_the_shift_cash()
    {
        using var s = new TestShop();
        // Put cash in the drawer with a sale on the cashier's shift.
        var item = s.NewItem("Grease", 500, openingQty: 10, cost: 300);
        s.CashSale(s.Cashier, (item.Id, 2));
        var shift = s.Shifts.GetOpenShift()!;
        var before = s.Shifts.GetSummary(shift.Id).ExpectedCash;

        var cat = s.Expenses.GetCategories().First();
        var e = s.Expenses.AddExpense(s.Cashier, cat.Id, s.CashId, 150, "Tea");
        Assert.Equal(s.Cashier.UserId, e.UserId);
        Assert.Equal(before - 150, s.Shifts.GetSummary(shift.Id).ExpectedCash);
        Assert.Equal(150, s.Shifts.GetSummary(shift.Id).CashExpenses);
    }

    [Fact]
    public void Cashier_cannot_pay_from_bank_or_add_categories()
    {
        using var s = new TestShop();
        var cat = s.Expenses.GetCategories().First();
        var ex = Assert.Throws<BusinessException>(() => s.Expenses.AddExpense(s.Cashier, cat.Id, s.BankId, 100, "Fuel"));
        Assert.Contains("cash drawer only", ex.Message);
        Assert.ThrowsAny<Exception>(() => s.Expenses.SaveCategory(s.Cashier, new ExpenseCategory { Name = "Snacks", IsActive = true }));
        // The manager / admin still can.
        s.Expenses.AddExpense(s.Admin, cat.Id, s.BankId, 100, "Fuel");
        s.Expenses.SaveCategory(s.Admin, new ExpenseCategory { Name = "Snacks", IsActive = true });
    }

    [Fact]
    public void Cashier_sees_only_own_expenses()
    {
        using var s = new TestShop();
        var cat = s.Expenses.GetCategories().First();
        s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 100, "Rent part");
        s.Expenses.AddExpense(s.Cashier, cat.Id, s.CashId, 50, "Tea");
        var today = s.Clock.Now.Date;
        Assert.Equal(2, s.Expenses.GetExpenses(today, today).Count);
        var own = s.Expenses.GetExpenses(today, today, userId: s.Cashier.UserId);
        Assert.Equal("Tea", Assert.Single(own).Description);
    }
}
