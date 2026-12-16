using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.App.ViewModels;

public sealed record SummaryLine(string Label, decimal Amount, bool Strong = false);

public sealed partial class ShiftViewModel : ViewModelBase
{
    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _countedText = "";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private decimal _systemCash;
    [ObservableProperty] private decimal _expectedCash;
    [ObservableProperty] private string _headline = "";
    [ObservableProperty] private string _differenceText = "";
    [ObservableProperty] private bool _differenceNegative;
    /// <summary>A shift is open but it belongs to another user.</summary>
    [ObservableProperty] private bool _isOther;
    [ObservableProperty] private bool _canClose;
    [ObservableProperty] private string _statusText = "SHIFT CLOSED";
    [ObservableProperty] private string _otherNote = "";
    [ObservableProperty] private string _recentTitle = "Recent shifts";

    public ObservableCollection<SummaryLine> Lines { get; } = new();
    public ObservableCollection<Shift> Recent { get; } = new();
    public bool CanSeeDaily => Session.Can(Permission.ViewReports);

    public override void OnActivated() => Load();

    partial void OnCountedTextChanged(string value) => UpdateDifference();

    [RelayCommand]
    private void Load() => Try(() =>
    {
        Session.RefreshShift();
        var shift = Session.OpenShift;
        IsOpen = shift != null;
        IsOther = shift != null && !Session.IsMyShift;
        CanClose = shift != null && (Session.IsMyShift || Session.Can(Permission.CloseAnyShift));
        StatusText = shift == null ? "SHIFT CLOSED" : IsOther ? "ANOTHER USER'S SHIFT" : "YOUR SHIFT IS OPEN";
        OtherNote = IsOther
            ? Loc.T($"To sell, count the cash in the drawer and take over. {Session.OtherShiftOwner}'s shift closes with your count and a new shift opens in your name.")
            : "";
        Lines.Clear();
        CountedText = "";
        Notes = "";
        if (shift == null)
        {
            SystemCash = AppHost.Shifts.SystemCash();
            ExpectedCash = SystemCash;
            Headline = Loc.T("No shift is open. Count the cash in the drawer and open a shift to start selling.");
        }
        else
        {
            var s = AppHost.Shifts.GetSummary(shift.Id);
            ExpectedCash = s.ExpectedCash;
            Headline = IsOther
                ? Loc.T($"The shift of {s.Shift.User?.FullName} is open since {shift.OpenedAt:hh:mm tt, dd MMM}. {s.InvoiceCount} invoice(s).")
                : Loc.T($"Your shift is open since {shift.OpenedAt:hh:mm tt, dd MMM}. {s.InvoiceCount} invoice(s).");
            Lines.Add(new SummaryLine("Opening cash", shift.OpeningCash));
            Lines.Add(new SummaryLine("+ Cash sales", s.CashSales));
            Lines.Add(new SummaryLine("+ Received from customers", s.CustomerReceipts));
            Lines.Add(new SummaryLine("+ Other cash in", s.OtherCashIn));
            Lines.Add(new SummaryLine("− Refunds", -s.CashRefunds));
            Lines.Add(new SummaryLine("− Expenses", -s.CashExpenses));
            Lines.Add(new SummaryLine("− Purchases & supplier payments", -s.CashPurchasesAndPayments));
            Lines.Add(new SummaryLine("− Other cash out", -s.OtherCashOut));
            Lines.Add(new SummaryLine("Expected cash in drawer", s.ExpectedCash, true));
            Lines.Add(new SummaryLine("Total sales (all methods)", s.TotalSales));
            Lines.Add(new SummaryLine("  of which card / bank", s.NonCashSales));
            Lines.Add(new SummaryLine("  of which on credit", s.CreditSales));
            Lines.Add(new SummaryLine("Returns", s.Returns));
        }
        Recent.Clear();
        // Cashiers see their own shifts; managers see everybody's.
        var all = Session.Can(Permission.CloseAnyShift);
        RecentTitle = all ? "Recent shifts" : "Your recent shifts";
        foreach (var r in AppHost.Shifts.GetShifts(DateTime.Today.AddDays(-14), DateTime.Today, all ? null : Session.User?.Id)) Recent.Add(r);
        UpdateDifference();
    });

    private void UpdateDifference()
    {
        if (string.IsNullOrWhiteSpace(CountedText) || !Ui.TryParseDecimal(CountedText, out var c))
        {
            DifferenceText = "";
            return;
        }
        var d = c - ExpectedCash;
        DifferenceNegative = d < 0;
        DifferenceText = d == 0 ? "Cash matches exactly." : d > 0 ? $"Excess {Ui.Money(d)}" : $"Short {Ui.Money(-d)}";
    }

    [RelayCommand]
    private void Open()
    {
        if (string.IsNullOrWhiteSpace(CountedText))
        {
            Dialogs.Error("Count the cash in the drawer and enter the amount.");
            return;
        }
        Try(() =>
        {
            var counted = Ui.ParseDecimal(CountedText, "Counted cash");
            var how = OpeningDifference.ShortExcess;
            if (counted != SystemCash)
            {
                var diff = counted - SystemCash;
                if (!AppHost.Shifts.CashHasHistory())
                {
                    // First count ever: the shop's starting cash. Not profit.
                    if (!Dialogs.Confirm($"This is the first cash count.\n{Ui.Money(counted)} will be recorded as the opening cash in the drawer. It is not counted as profit.",
                            "Opening cash", "Open shift", "Cancel")) return;
                }
                else
                {
                    var choice = Dialogs.Choose("Cash does not match",
                        $"The books show {Ui.Money(SystemCash)} in cash but you counted {Ui.Money(counted)}.\n" +
                        (diff > 0 ? $"There is {Ui.Money(diff)} more in the drawer. Why?" : $"There is {Ui.Money(-diff)} less in the drawer. Why?"),
                        "Cancel",
                        diff > 0 ? "The owner put this money in (not profit)" : "The owner took this money out (not a loss)",
                        diff > 0 ? "Cash excess (counted as profit)" : "Cash short (counted as a loss)");
                    if (choice == null) return;
                    how = choice == 0 ? OpeningDifference.OwnerMoney : OpeningDifference.ShortExcess;
                }
            }
            AppHost.Shifts.Open(Session.Actor, counted, Notes, how);
            Session.RefreshShift();
            Dialogs.Success("Shift opened. You can start selling.");
            Load();
        });
    }

    [RelayCommand]
    private void Close()
    {
        if (string.IsNullOrWhiteSpace(CountedText))
        {
            Dialogs.Error("Count the cash in the drawer and enter the amount.");
            return;
        }
        Try(() =>
        {
            var counted = Ui.ParseDecimal(CountedText, "Counted cash");
            var diff = counted - ExpectedCash;
            if (!Dialogs.Confirm($"Close the shift with {Ui.Money(counted)} counted?" +
                                 (diff == 0 ? "" : $"\n{(diff > 0 ? "Excess" : "Short")} of {Ui.Money(Math.Abs(diff))} will be recorded."),
                    "Close shift", "Close shift", "Cancel")) return;
            var shift = AppHost.Shifts.Close(Session.Actor, counted, Notes);
            Session.RefreshShift();
            try { AppHost.Backup.BackupNow("shift-close"); } catch (Exception ex) { Ui.LogError(ex); }
            Load();
            if (CanSeeDaily && Dialogs.Confirm("Shift closed. Open today's Daily Report?", "Shift closed", "Open report", "Not now"))
                ReportWindow.Show(new ReportParameters { Kind = ReportKind.DailyReport, From = shift.OpenedAt.Date, To = shift.OpenedAt.Date });
        });
    }

    [RelayCommand]
    private void TakeOver()
    {
        if (string.IsNullOrWhiteSpace(CountedText))
        {
            Dialogs.Error("Count the cash in the drawer and enter the amount.");
            return;
        }
        Try(() =>
        {
            var counted = Ui.ParseDecimal(CountedText, "Counted cash");
            var owner = Session.OtherShiftOwner;
            var diff = counted - ExpectedCash;
            if (!Dialogs.Confirm($"Take over the shift of {owner} with {Ui.Money(counted)} counted in the drawer?" +
                                 (diff == 0 ? "" : $"\n{(diff > 0 ? "Excess" : "Short")} of {Ui.Money(Math.Abs(diff))} will be recorded on {owner}'s shift."),
                    "Take over shift", "Take over", "Cancel")) return;
            AppHost.Shifts.TakeOver(Session.Actor, counted, Notes);
            Session.RefreshShift();
            try { AppHost.Backup.BackupNow("shift-close"); } catch (Exception ex) { Ui.LogError(ex); }
            Dialogs.Success("The shift is now yours. You can start selling.");
            Load();
        });
    }

    [RelayCommand]
    private void DailyReport() =>
        ReportWindow.Show(new ReportParameters { Kind = ReportKind.DailyReport, From = DateTime.Today, To = DateTime.Today });
}
