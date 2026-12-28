using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OfflinePos.App.Printing;
using OfflinePos.App.ViewModels;
using OfflinePos.App.Views;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// Self-test: <c>OfflinePOS.exe --smoke report.txt</c>. Uses a throw-away database, drives the real sign-in flow
/// (login, forced password change), then opens every page, dialog and report and records any error.
/// Exit code 0 = all passed.
/// </summary>
public static class SmokeTest
{
    public static bool Active { get; private set; }
    private static string _reportPath = "smoke.txt";
    private static readonly StringBuilder Log = new();
    private static readonly List<string> Errors = new();
    private static readonly List<string> BindingErrors = new();
    private static string _step = "startup";
    private static int _state;
    private static DispatcherTimer? _driver;

    public static string? DataFolder { get; private set; }
    /// <summary>Language to test ("en" or "ur"), from --lang.</summary>
    public static string? Language { get; private set; }
    /// <summary>Folder for screenshots of every screen and dialog, from --shots.</summary>
    public static string? ShotsFolder { get; private set; }
    /// <summary>--demo: fill the throw-away database with a month of realistic shop history for screenshots.</summary>
    public static bool Demo { get; private set; }

    /// <summary>Parses the command line. Returns true when the program should run in self-test mode.</summary>
    public static bool Setup(string[] args)
    {
        var i = Array.IndexOf(args, "--smoke");
        if (i < 0) return false;
        Active = true;
        Dialogs.Headless = true;
        if (i + 1 < args.Length) _reportPath = Path.GetFullPath(args[i + 1]);
        var c = Array.IndexOf(args, "--culture");
        if (c >= 0 && c + 1 < args.Length)
        {
            var culture = new CultureInfo(args[c + 1]);
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
            Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = culture;
        }
        var l = Array.IndexOf(args, "--lang");
        if (l >= 0 && l + 1 < args.Length) Language = args[l + 1];
        Demo = args.Contains("--demo");
        var sh = Array.IndexOf(args, "--shots");
        if (sh >= 0 && sh + 1 < args.Length) { ShotsFolder = Path.GetFullPath(args[sh + 1]); Directory.CreateDirectory(ShotsFolder); }
        DataFolder = Path.Combine(Path.GetTempPath(), "OfflinePOS-smoke-" + Guid.NewGuid().ToString("N")[..8]);
        Line($"Smoke test {DateTime.Now:yyyy-MM-dd HH:mm:ss}  culture={CultureInfo.CurrentCulture.Name}  os={Environment.OSVersion}  data={DataFolder}");

        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingListener());
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

        // Watchdog: never hang the build machine.
        new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromMinutes(6));
            Errors.Add($"TIMEOUT during step '{_step}' (state {_state})");
            Finish();
            Environment.Exit(3);
        }) { IsBackground = true }.Start();

        _driver = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _driver.Tick += (_, _) => Drive();
        _driver.Start();
        return true;
    }

    /// <summary>Runs once the database is open, before the login window.</summary>
    public static void AfterDatabase()
    {
        if (!Demo) return;
        try { DemoData.ShopSettings(); }
        catch (Exception ex) { Record(ex); }
    }

    public static void Record(Exception ex)
    {
        Errors.Add($"[{_step}] {ex}");
        Line($"   !! {ex.GetType().Name}: {ex.Message}");
    }

    private static void Line(string s) => Log.AppendLine(s);

    private static IEnumerable<T> Descendants<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root == null) yield break;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Descendants<T>(c)) yield return d;
        }
    }

    private static T? Find<T>() where T : Window =>
        Application.Current.Windows.OfType<T>().FirstOrDefault(w => w.IsLoaded);

    private static void Post(Action a) => Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, a);

    /// <summary>Plays the user's part in the sign-in flow, one step per timer tick.</summary>
    private static void Drive()
    {
        try
        {
            switch (_state)
            {
                case 0 when Find<LoginWindow>() is { } login:
                    _step = "login";
                    Line("STEP login window shown");
                    _state = 1; // set first: the pump below lets this timer tick again
                    Pump(400);
                    Shot(login, "login");
                    login.UsernameBox.Text = "admin";
                    login.PasswordBox.Password = Core.Data.Database.DefaultAdminPassword;
                    Post(() => login.SignInButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
                    break;
                case 1 when Find<ChangePasswordWindow>() is { } cp:
                    _step = "change password";
                    Line("STEP forced change-password window shown");
                    cp.NewBox.Password = "Smoke-1234";
                    cp.ConfirmBox.Password = "Smoke-1234";
                    _state = 2;
                    Post(() => cp.SaveButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
                    break;
                case 2 when Application.Current.MainWindow is MainWindow { IsLoaded: true }:
                    _step = "main window";
                    Line("STEP main window shown");
                    _state = 3;
                    _driver!.Stop();
                    Post(RunPages);
                    break;
            }
        }
        catch (Exception ex)
        {
            Record(ex);
        }
    }

    private static void Pump(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        do
        {
            var frame = new DispatcherFrame();
            Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(15);
        } while (DateTime.UtcNow < end);
    }

    private static void Step(string name, Action action, int pumpMs = 600)
    {
        _step = name;
        var before = Errors.Count;
        var dialogsBefore = Dialogs.HeadlessLog.Count;
        try
        {
            action();
            Pump(pumpMs);
        }
        catch (Exception ex)
        {
            Record(ex);
        }
        foreach (var d in Dialogs.HeadlessLog.Skip(dialogsBefore))
        {
            Line($"   dialog: {d}");
            if (d.StartsWith("Error")) Errors.Add($"[{name}] error dialog: {d}");
        }
        Line($"{(Errors.Count == before ? "PASS" : "FAIL")} {name}");
    }

    /// <summary>
    /// Every table on screen: no heading may be cut off, and the heading of a number column must be
    /// right-aligned so it sits above its numbers.
    /// </summary>
    private static void CheckGrids(FrameworkElement root, string where)
    {
        try
        {
            root.UpdateLayout();
            Pump(50);
            void Walk(DependencyObject d)
            {
                if (d is DataGrid g)
                {
                    if (g.IsVisible && g.ActualWidth > 0) CheckGrid(g, where);
                    return;
                }
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
            }
            Walk(root);
        }
        catch (Exception ex) { Errors.Add($"[grid check {where}] {ex.Message}"); }
    }

    private static void CheckGrid(DataGrid g, string where)
    {
        foreach (var col in g.Columns)
        {
            if (col.Visibility != Visibility.Visible || col.Header is not string h || h.Length == 0) continue;
            var need = GridBehavior.HeaderWidth(g, h) + 20;
            if (col.ActualWidth + 0.5 < need)
                Errors.Add($"[{where}] heading \"{h}\" is cut off ({col.ActualWidth:0} px, needs {need:0})");
            if (GridBehavior.IsRightAligned(col, g))
            {
                var align = HorizontalAlignment.Left;
                for (var st = col.HeaderStyle; st != null; st = st.BasedOn)
                {
                    var setter = st.Setters.OfType<Setter>().FirstOrDefault(x => x.Property == Control.HorizontalContentAlignmentProperty);
                    if (setter != null) { align = (HorizontalAlignment)setter.Value; break; }
                }
                if (align != HorizontalAlignment.Right)
                    Errors.Add($"[{where}] heading \"{h}\" is not above its numbers (not right-aligned)");
            }
        }
    }

    /// <summary>Every visible button that is not inside a scrolling area must be fully on screen.</summary>
    private static void CheckButtons(Window w, string what)
    {
        w.UpdateLayout();
        void Walk(DependencyObject d)
        {
            if (d is ScrollViewer) return;
            if (d is Button b && b.IsVisible && b.ActualWidth > 0) CheckInside(w, b, $"{what} button '{(b.Content as string) ?? b.Name}'");
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(w);
    }

    /// <summary>The element must be fully inside the window (not cut off at the bottom or right).</summary>
    private static void CheckInside(Window w, FrameworkElement el, string what)
    {
        w.UpdateLayout();
        if (!el.IsVisible) { Errors.Add($"{what} is not visible"); return; }
        if (!el.IsDescendantOf(w)) return;
        var r = el.TransformToAncestor(w).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
        if (r.Bottom > w.ActualHeight + 1 || r.Right > w.ActualWidth + 1 || r.Top < -1 || r.Left < -1)
            Errors.Add($"{what} is cut off: {r} in {w.ActualWidth:0}x{w.ActualHeight:0}");
    }

    /// <summary>
    /// Every table on the page fits its width (less important columns step aside on a small screen)
    /// and no value in a fixed column is cut off: names, places and amounts are shown in full.
    /// </summary>
    private static void CheckTablesFit(Window w, string what)
    {
        w.UpdateLayout();
        foreach (var g in Descendants<DataGrid>(w).Where(g => g.IsVisible && g.Items.Count > 0))
        {
            var sv = Ui.FindChild<ScrollViewer>(g);
            var hidden = g.Columns.Where(c => c.Visibility != Visibility.Visible && c.Header is string).Select(c => (string)c.Header);
            Line($"   {what} table {g.Name}: {g.ActualWidth:0} wide, sideways scroll {sv?.ScrollableWidth:0}, hidden: {string.Join(", ", hidden)}");
            if (sv != null && sv.ScrollableWidth > 1) Errors.Add($"{what} table {g.Name} does not fit: scrolls sideways by {sv.ScrollableWidth:0}");
            foreach (var col in g.Columns.Where(c => c.Visibility == Visibility.Visible && c.Width.IsAbsolute))
                foreach (var item in g.Items.Cast<object>().Take(20))
                {
                    if (col.GetCellContent(item) is not FrameworkElement fe || !fe.IsVisible) continue;
                    fe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    if (fe.DesiredSize.Width > col.ActualWidth - 18 && fe.DesiredSize.Width < GridBehavior.MaxFitWidth - 22)
                    {
                        Errors.Add($"{what} column {col.Header} cuts off a value: needs {fe.DesiredSize.Width:0}, has {col.ActualWidth - 20:0}");
                        break;
                    }
                }
        }
    }

    private static void ShowWindow(string name, Func<Window> make, Action<Window>? test = null) => Step(name, () =>
    {
        var w = make();
        w.Owner = Application.Current.MainWindow;
        w.Show();
        Pump(500);
        Shot(w, name);
        test?.Invoke(w);
        w.Close();
    });

    private static void RunPages()
    {
        try
        {
            var actor = AppHost.Session.Actor;
            int itemId = 0, item2 = 0, customerId = 0, supplierId = 0, saleId = 0, purchaseId = 0;
            int cashId = AppHost.Accounts.GetAccounts().First(a => a.IsSystem).Id;

            Step("language", () =>
            {
                Line($"   language={Loc.Language} strings={Loc.Count} rtl={Application.Current.MainWindow?.FlowDirection}");
                if (Language == "ur" && (Loc.Count < 500 || Application.Current.MainWindow?.FlowDirection != FlowDirection.RightToLeft))
                    Errors.Add("[language] Urdu was requested but the translation did not load");
                if (Language == "ur" && Loc.T("Dashboard") == "Dashboard") Errors.Add("[language] 'Dashboard' is not translated");
            }, 10);
            if (Demo)
            {
                Step("demo data", () =>
                {
                    var log = new List<string>();
                    var sw = Stopwatch.StartNew();
                    DemoData.Seed(actor, log);
                    foreach (var l in log) Line("   " + l);
                    Line($"   demo seed took {sw.Elapsed.TotalSeconds:0.0}s");
                    if (Application.Current.MainWindow is Window mw)
                    {
                        mw.WindowState = WindowState.Normal;
                        mw.Width = 1366;
                        mw.Height = 768;
                    }
                }, 300);
            }
            Step("seed data", () =>
            {
                if (AppHost.Shifts.GetOpenShift() == null) AppHost.Shifts.Open(actor, 0, "smoke");
                AppHost.Session.RefreshShift();
                var unit = AppHost.Catalog.GetUnits().First();
                var cat = AppHost.Catalog.GetCategories().First();
                itemId = AppHost.Catalog.SaveItem(actor, new ItemInput
                {
                    Code = "A1", Name = "Spark Plug (Champion)", CategoryId = cat.Id, UnitId = unit.Id, SalePrice = 150, CostPrice = 100,
                    MaxDiscountType = DiscountType.Percent, MaxDiscountValue = 10, ReorderLevel = 5, OpeningQty = 20, Barcode = AppHost.Catalog.GenerateBarcode(),
                    Shelf = "A", Row = "2", Cabin = "7"
                }).Id;
                item2 = AppHost.Catalog.SaveItem(actor, new ItemInput
                {
                    Code = "A2", Name = "Fuse Set 15A", CategoryId = cat.Id, UnitId = unit.Id, SalePrice = 80, CostPrice = 50,
                    MaxDiscountType = DiscountType.Fixed, MaxDiscountValue = 5, ReorderLevel = 10, OpeningQty = 3
                }).Id;
                customerId = AppHost.Parties.SaveParty(actor, new Party { Type = PartyType.Customer, Name = "Ali Autos Workshop", CreditLimit = 5000 }, 100).Id;
                supplierId = AppHost.Parties.SaveParty(actor, new Party { Type = PartyType.Supplier, Name = "Lahore Spare Parts House" }, 200).Id;
                purchaseId = AppHost.Purchases.CreatePurchase(actor, new PurchaseRequest
                {
                    SupplierId = supplierId, Lines = { new PurchaseLineRequest { ItemId = itemId, Qty = 10, UnitCost = 105 } },
                    PaidAccountId = cashId, PaidAmount = 0
                }).Id;
                saleId = AppHost.Sales.CompleteSale(actor, new SaleRequest
                {
                    CustomerId = customerId,
                    Lines = { new SaleLineRequest { ItemId = itemId, Qty = 2, DiscountPerUnit = 5 }, new SaleLineRequest { ItemId = item2, Qty = 1 } },
                    Payments = { new PaymentRequest { AccountId = cashId, Amount = 200 } }
                }).Sale.Id;
                AppHost.Sales.CompleteSale(actor, new SaleRequest
                {
                    Lines = { new SaleLineRequest { ItemId = item2, Qty = 1 } },
                    Payments = { new PaymentRequest { AccountId = cashId, Amount = 100 } }
                });
                var expCat = AppHost.Expenses.GetCategories().First();
                AppHost.Expenses.AddExpense(actor, expCat.Id, cashId, 50, "Tea for customers");
            });

            var main = MainViewModel.Instance!;
            foreach (var nav in main.Items.ToList())
                Step($"page {nav.Key}", () => { main.Navigate(nav.Key); Pump(1200); Shot(Application.Current.MainWindow, "page " + nav.Key); }, 300);
            // Second visit re-runs OnActivated with data present.
            foreach (var nav in main.Items.ToList())
                Step($"page {nav.Key} (again)", () => main.Navigate(nav.Key), 800);

            // POS with a bill on it, then put on hold so the till is empty again.
            Step("pos with bill", () =>
            {
                main.Navigate("pos");
                if (main.Current is not PosViewModel pos) return;
                pos.PickResult(AppHost.Catalog.GetItem(itemId));
                pos.PickResult(AppHost.Catalog.GetItem(itemId));
                pos.PickResult(AppHost.Catalog.GetItem(item2));
                Pump(800);
                if (pos.Lines.Count != 2) Errors.Add($"[pos with bill] expected 2 lines, got {pos.Lines.Count}");
                Shot(Application.Current.MainWindow, "page pos with bill");
                pos.HoldCommand.Execute(null);
                Pump(300);
                if (pos.HasItems) Errors.Add("[pos with bill] bill was not cleared after hold");
            });

            // Repair bill: a buyer's name and service charges on the till.
            Step("pos service charge and walk-in name", () =>
            {
                main.Navigate("pos");
                Pump(400);
                if (main.Current is not PosViewModel pos) { Errors.Add("[pos service] POS page not open"); return; }
                pos.PickResult(AppHost.Catalog.GetItem(itemId));
                pos.WalkInName = "Haji Sahib";
                pos.ServiceText = "500";
                pos.ServiceNote = "Tractor engine repair";
                Pump(600);
                var expected = pos.Lines[0].LineTotal + 500;
                if (pos.Total != expected) Errors.Add($"[pos service] total is {pos.Total}, expected {expected}");
                Shot(Application.Current.MainWindow, "page pos service charge");
                pos.HoldCommand.Execute(null);
                Pump(300);
                if (pos.HasBill || pos.WalkInName.Length > 0) Errors.Add("[pos service] bill was not cleared after hold");
            });

            // A saved credit invoice and purchase are opened for editing, and missing prices are typed in bulk.
            Step("edit invoice on the till", () =>
            {
                main.Navigate("pos");
                Pump(400);
                if (main.Current is not PosViewModel pos) { Errors.Add("[edit invoice] POS page not open"); return; }
                var customer = AppHost.Parties.SaveParty(AppHost.Session.Actor, new Party { Type = PartyType.Customer, Name = "Edit Check", CreditLimit = 100000 });
                pos.PickResult(AppHost.Catalog.GetItem(itemId));
                pos.Customer = customer;
                pos.ServiceText = "200";
                Pump(300);
                var req = new SaleRequest
                {
                    CustomerId = customer.Id, ServiceCharge = 200,
                    Lines = { new SaleLineRequest { ItemId = itemId, Qty = 1 } }
                };
                pos.HoldCommand.Execute(null);
                var saved = AppHost.Sales.GetSale(AppHost.Sales.CompleteSale(AppHost.Session.Actor, req).Sale.Id)!;
                pos.BeginEdit(saved);
                Pump(600);
                if (pos.EditingText == null || pos.Total != saved.Total) Errors.Add($"[edit invoice] loaded total {pos.Total}, expected {saved.Total}");
                Shot(Application.Current.MainWindow, "page pos editing invoice");
                var pay = new PaymentWindow(pos.Total, pos.CustomerForPayment(), PayMode.Cash);
                pos.PrefillEditPayment(pay);
                pay.Show();
                Pump(600);
                Shot(pay, "dialog payment of edited credit invoice");
                pay.Close();
                pos.CancelEditCommand.Execute(null);
                Pump(300);
                if (pos.EditingText != null || pos.HasBill) Errors.Add("[edit invoice] cancel did not clear the edit");
            });
            Step("edit purchase saves", () =>
            {
                var item = AppHost.Catalog.GetItem(itemId)!;
                var before = item.StockQty;
                var p = AppHost.Purchases.CreatePurchase(AppHost.Session.Actor, new PurchaseRequest
                {
                    PaidAmount = 30, Lines = { new PurchaseLineRequest { ItemId = itemId, Qty = 3, UnitCost = 10 } }
                });
                var w = new PurchaseEntryWindow(AppHost.Purchases.GetPurchase(p.Id));
                w.Show();
                Pump(600);
                if (w.Lines.Count != 1 || w.Lines[0].Qty != 3 || w.Lines[0].Cost != 10) Errors.Add("[edit purchase] the purchase was not filled in");
                Shot(w, "dialog edit purchase");
                w.Lines[0].QtyText = "2";
                ((System.Windows.Controls.TextBox)w.FindName("PaidBox")).Text = "20";
                typeof(PurchaseEntryWindow).GetMethod("Save_Click", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(w, new object[] { w, new RoutedEventArgs() });
                Pump(500);
                var now = AppHost.Catalog.GetItem(itemId)!.StockQty;
                if (now != before + 2) Errors.Add($"[edit purchase] stock is {now}, expected {before + 2}");
            });
            Step("bulk prices", () =>
            {
                var like = AppHost.Catalog.GetItem(itemId)!;
                var added = AppHost.Catalog.SaveItem(AppHost.Session.Actor, new ItemInput
                {
                    Code = AppHost.Catalog.SuggestCode(), Name = "Bulk price check", CategoryId = like.CategoryId, UnitId = like.UnitId, OpeningQty = 3
                });
                var w = new BulkPriceWindow();
                w.Show();
                Pump(600);
                var row = w.Rows.FirstOrDefault(r => r.Item.Id == added.Id);
                if (row == null) { Errors.Add("[bulk prices] the new item is not listed"); w.Close(); return; }
                row.CostText = "40";
                row.PriceText = "55";
                Shot(w, "dialog set prices");
                w.Save();
                Pump(400);
                var after = AppHost.Catalog.GetItem(added.Id)!;
                if (after.SalePrice != 55 || after.StockValue != 120) Errors.Add($"[bulk prices] saved price {after.SalePrice}, value {after.StockValue}");
                w.Close();
            });

            // The real buttons: an edited invoice is saved through Take payment, and the price pop-ups are answered.
            Step("edited invoice saved with Take payment", () =>
            {
                main.Navigate("pos");
                Pump(400);
                if (main.Current is not PosViewModel pos) { Errors.Add("[save edit] POS page not open"); return; }
                foreach (var credit in new[] { true, false })
                {
                    var name = credit ? "Edit Pay Credit" : "Edit Pay Cash";
                    var customer = AppHost.Parties.SaveParty(AppHost.Session.Actor, new Party { Type = PartyType.Customer, Name = name });
                    var stockBefore = AppHost.Catalog.GetItem(itemId)!.StockQty;
                    var price = AppHost.Catalog.GetItem(itemId)!.SalePrice;
                    var req = new SaleRequest { CustomerId = customer.Id, Lines = { new SaleLineRequest { ItemId = itemId, Qty = 2 } } };
                    if (!credit) req.Payments.Add(new PaymentRequest { AccountId = AppHost.Accounts.GetAccounts().First(a => a.IsSystem).Id, Amount = price * 2 });
                    var old = AppHost.Sales.GetSale(AppHost.Sales.CompleteSale(AppHost.Session.Actor, req).Sale.Id)!;

                    pos.BeginEdit(old);
                    pos.Lines[0].Qty = 1;
                    Pump(300);
                    AnswerWindows(() => pos.PayCommand.Execute(null), w =>
                    {
                        if (w is not PaymentWindow) return false;
                        ((System.Windows.Controls.CheckBox)w.FindName("PrintCheck")).IsChecked = false;
                        Shot(w, credit ? "dialog save edited credit invoice" : "dialog save edited cash invoice");
                        Click((System.Windows.Controls.Button)w.FindName("CompleteButton"));
                        return true;
                    });
                    Pump(500);

                    var sale = pos.LastSale;
                    if (sale == null || sale.Id == old.Id || sale.Total != price) { Errors.Add($"[save edit] {name}: the corrected invoice was not saved"); pos.CancelEditCommand.Execute(null); continue; }
                    var stock = AppHost.Catalog.GetItem(itemId)!.StockQty;
                    if (stock != stockBefore - 1) Errors.Add($"[save edit] {name}: stock is {stock}, expected {stockBefore - 1}");
                    var balance = AppHost.Parties.GetParty(customer.Id)!.Balance;
                    if (balance != (credit ? price : 0)) Errors.Add($"[save edit] {name}: balance is {balance}");
                    if (sale.CreditAmount != (credit ? price : 0)) Errors.Add($"[save edit] {name}: credit on the new invoice is {sale.CreditAmount}");
                    if (AppHost.Sales.GetSale(old.Id)!.ReturnedAmount != old.Total) Errors.Add($"[save edit] {name}: the old invoice was not reversed");
                    if (pos.EditingText != null || pos.HasBill) Errors.Add($"[save edit] {name}: the till was not cleared");
                }
            });
            Step("price pop-ups on the till", () =>
            {
                main.Navigate("pos");
                Pump(400);
                if (main.Current is not PosViewModel pos) { Errors.Add("[pop-ups] POS page not open"); return; }
                var like = AppHost.Catalog.GetItem(itemId)!;
                var added = AppHost.Catalog.SaveItem(AppHost.Session.Actor, new ItemInput
                {
                    Code = AppHost.Catalog.SuggestCode(), Name = "Popup check", CategoryId = like.CategoryId, UnitId = like.UnitId, OpeningQty = 3
                });
                pos.OnActivated();
                var asked = new List<string>();
                var headless = Dialogs.Headless;
                Dialogs.Headless = false;
                try
                {
                    AnswerWindows(() => pos.PickResult(AppHost.Catalog.GetItem(added.Id)), w =>
                    {
                        var box = Find<System.Windows.Controls.TextBox>(w).FirstOrDefault();
                        var ok = Find<System.Windows.Controls.Button>(w).FirstOrDefault(b => b.IsDefault);
                        if (box == null || ok == null) return false;
                        asked.Add(w.Title);
                        box.Text = asked.Count == 1 ? "80" : "50";
                        Shot(w, $"dialog price popup {asked.Count}");
                        Click(ok);
                        return true;
                    });
                }
                finally { Dialogs.Headless = headless; }
                Pump(400);
                var after = AppHost.Catalog.GetItem(added.Id)!;
                if (asked.Count != 2) Errors.Add($"[pop-ups] {asked.Count} pop-up(s) shown, expected 2: {string.Join(", ", asked)}");
                if (after.SalePrice != 80 || after.StockValue != 150) Errors.Add($"[pop-ups] saved price {after.SalePrice}, stock value {after.StockValue}");
                if (pos.Total != 80) Errors.Add($"[pop-ups] bill total is {pos.Total}, expected 80");
                pos.HoldCommand.Execute(null);
                Pump(300);
            });

            // An unknown name or barcode can be added from the till.
            Step("pos offers to add a missing item", () =>
            {
                main.Navigate("pos");
                Pump(400);
                if (main.Current is not PosViewModel pos) { Errors.Add("[pos new item] POS page not open"); return; }
                pos.SearchText = "no such part xyz";
                Pump(500);
                var button = Descendants<PosView>(Application.Current.MainWindow).FirstOrDefault()?.FindName("AddNewItemButton") as Button;
                if (pos.MissingText != "no such part xyz" || button is not { IsVisible: true }) Errors.Add("[pos new item] no offer to add the item");
                Shot(Application.Current.MainWindow, "page pos item not found");
                pos.SearchText = "spark plug";
                Pump(500);
                if (pos.MissingText != null) Errors.Add("[pos new item] offer stays although the item is found");
                pos.SearchText = "";
            });

            // Item place: the cashier sees shelf / row / cabin in the search list and on the bill line.
            Step("pos search shows item place", () =>
            {
                main.Navigate("pos");
                Pump(400);
                if (main.Current is not PosViewModel pos) { Errors.Add("[pos place] POS page not open"); return; }
                pos.SearchText = "spark plug";
                Pump(700);
                var hit = pos.SearchResults.FirstOrDefault(i => i.Id == itemId);
                if (hit == null) { Errors.Add("[pos place] spark plug not in search results"); return; }
                if (hit.LocationText != "Shelf A · Row 2 · Cabin 7") Errors.Add($"[pos place] result place is '{hit.LocationText}'");
                var view = Descendants<PosView>(Application.Current.MainWindow).FirstOrDefault();
                var list = view?.FindName("ResultsList") as ListBox;
                var badges = list == null ? new List<LocationBadge>() : Descendants<LocationBadge>(list).Where(b => b.IsVisible).ToList();
                Line($"   pos search: {pos.SearchResults.Count} results, badges shown: {string.Join(" | ", badges.Select(b => b.Text))}");
                if (!badges.Any(b => b.Text == "Shelf A · Row 2 · Cabin 7")) Errors.Add("[pos place] the search list does not show 'Shelf A · Row 2 · Cabin 7'");
                if (list != null && ShotsFolder != null && list.Parent is FrameworkElement popupBody) Shot(popupBody, "pos search with place");
                pos.PickResult(hit);
                Pump(600);
                var cart = view?.FindName("CartGrid") as ListBox;
                var lineBadge = cart == null ? null : Descendants<LocationBadge>(cart).FirstOrDefault(b => b.IsVisible);
                Line($"   bill line place: {lineBadge?.Text ?? "(none)"}");
                if (lineBadge?.Text != "Shelf A · Row 2 · Cabin 7") Errors.Add("[pos place] the bill line does not show the place");
                Shot(Application.Current.MainWindow, "page pos place on bill");
                pos.SearchText = "";
                pos.HoldCommand.Execute(null);
                Pump(300);
            });
            Step("items shelves tab", () =>
            {
                main.Navigate("items");
                Pump(600);
                if (main.Current is not ItemsViewModel ivm) { Errors.Add("[shelves] items page not open"); return; }
                var view = Descendants<ItemsView>(Application.Current.MainWindow).FirstOrDefault();
                if (view?.FindName("ShelvesTabButton") is not RadioButton tab) { Errors.Add("[shelves] no Shelves tab"); return; }
                tab.IsChecked = true;
                ivm.SelectedShelf = ivm.Shelves.FirstOrDefault(sh => sh.Shelf == "A") ?? ivm.SelectedShelf;
                Pump(700);
                Line($"   shelves: {string.Join(", ", ivm.Shelves.Select(sh => $"{sh.Title}={sh.Items}"))}; on selected: {ivm.ShelfItems.Count}");
                if (!ivm.Shelves.Any(sh => sh.Shelf == "A")) Errors.Add("[shelves] shelf A missing");
                if (!ivm.ShelfItems.Any(i => i.Id == itemId)) Errors.Add("[shelves] spark plug is not listed on shelf A");
                Shot(Application.Current.MainWindow, "page items shelves");
                // The items list filtered to shelf A, with its LOCATION column.
                if (view.FindName("ShelvesTab") is FrameworkElement && Descendants<RadioButton>(view).FirstOrDefault(r => r.Tag as string == "0") is { } first)
                {
                    first.IsChecked = true;
                    ivm.ShelfFilter = ivm.ShelfFilters.FirstOrDefault(sh => sh.Shelf == "A");
                    Pump(600);
                    if (ivm.Items.Any(i => !string.Equals(i.Shelf, "A", StringComparison.OrdinalIgnoreCase))) Errors.Add("[shelves] shelf filter shows other shelves");
                    Shot(Application.Current.MainWindow, "page items shelf filter");
                    ivm.ShelfFilter = ivm.ShelfFilters.FirstOrDefault();
                    Pump(200);
                }
            });

            // Small laptop (1366 × 768 at 125 %) and big monitor: everything must fit and nothing may be cut off.
            if (ShotsFolder != null && Application.Current.MainWindow is Views.MainWindow sizeWin)
            {
                foreach (var (label, w, h) in new[] { ("small", 1093.0, 614.0), ("large", 1920.0, 1040.0) })
                {
                    Step($"screen {label}", () =>
                    {
                        sizeWin.WindowState = WindowState.Normal;
                        sizeWin.Width = w;
                        sizeWin.Height = h;
                        Pump(600);
                        Line($"   {label}: window {sizeWin.ActualWidth:0}x{sizeWin.ActualHeight:0} compact={sizeWin.IsCompact} zoom={UiScale.Current:0.00}");
                        foreach (var key in new[] { "dashboard", "pos", "items", "sales", "purchases", "customers", "shift", "settings", "reports" })
                        {
                            main.Navigate(key);
                            Pump(700);
                            Shot(sizeWin, $"{label} page {key}");
                            CheckTablesFit(sizeWin, $"[{label} {key}]");
                        }
                        ShowWindow($"{label} dialog payment", () => new PaymentWindow(250, AppHost.Parties.GetParty(customerId), PayMode.Split));
                        // Dialogs as on a screen of this size (the CI screen itself is bigger than a small laptop).
                        Window Fit(Window d)
                        {
                            d.MaxWidth = Math.Min(d.MaxWidth, w - 12);
                            d.MaxHeight = Math.Min(d.MaxHeight, h - 12);
                            return d;
                        }
                        var dialogs = new (string Name, Func<Window> Make)[]
                        {
                            ("purchase entry", () =>
                            {
                                var pw = new PurchaseEntryWindow();
                                foreach (var it in AppHost.Catalog.GetItems().Take(12)) pw.AddForCheck(it);
                                return pw;
                            }),
                            ("purchase detail", () => new PurchaseDetailWindow(purchaseId)),
                            ("supplier return", () => new SupplierReturnWindow()),
                            ("sale detail", () => new SaleDetailWindow(saleId)),
                            ("return without invoice", () => new ReturnWithoutInvoiceWindow()),
                            ("item editor", () => new ItemEditorWindow(null)),
                            ("payment credit", () => new PaymentWindow(250, AppHost.Parties.GetParty(customerId), PayMode.Credit)),
                        };
                        // The widest reports on this screen: every value under its heading, nothing cut off.
                        foreach (var kind in new[] { ReportKind.SalesRegister, ReportKind.StockSummary, ReportKind.ItemSales, ReportKind.PurchaseRegister, ReportKind.Shifts })
                        {
                            var rp = new ReportParameters { Kind = kind, From = DateTime.Today.AddDays(-7), To = DateTime.Today };
                            ShowWindow($"{label} report {kind}", () => Fit(new ReportWindow(AppHost.Reports.Run(actor, rp))));
                        }
                        foreach (var (dn, make) in dialogs)
                            ShowWindow($"{label} dialog {dn}", () => Fit(make()), d => CheckButtons(d, $"[{label} {dn}]"));
                    }, 400);
                }
                Step("screen normal", () =>
                {
                    sizeWin.Width = 1366;
                    sizeWin.Height = 768;
                    Pump(600);
                });
            }

            // Another user's shift: the POS must refuse to sell until this user takes it over.
            Step("shift of another user", () =>
            {
                var u = AppHost.Users.SaveUser(actor, new User { Username = "counter2", FullName = "Bilal Counter", Role = Role.Cashier, IsActive = true }, "1234");
                var other = new Core.Common.Actor(u.Id, Role.Cashier, u.FullName);
                AppHost.Shifts.TakeOver(other, AppHost.Shifts.GetSummary(AppHost.Shifts.GetOpenShift()!.Id).ExpectedCash, null);
                AppHost.Session.RefreshShift();
                main.Navigate("pos");
                Pump(500);
                if (main.Current is PosViewModel pos && pos.ShiftOpen) Errors.Add("[other shift] POS allows selling on another user's shift");
                Shot(Application.Current.MainWindow, "page pos other user shift");
                main.Navigate("shift");
                Pump(700);
                if (main.Current is ShiftViewModel sv)
                {
                    if (!sv.IsOther) Errors.Add("[other shift] shift page does not show the other user's shift");
                    Shot(Application.Current.MainWindow, "page shift other user");
                    // Confirmation dialogs answer "no" in headless runs, so take over through the service like the button does.
                    AppHost.Shifts.TakeOver(actor, sv.ExpectedCash, null);
                    AppHost.Session.RefreshShift();
                    sv.LoadCommand.Execute(null);
                    if (sv.IsOther || !sv.CanClose) Errors.Add("[other shift] shift page did not update after take over");
                }
                if (!AppHost.Session.IsMyShift) Errors.Add("[other shift] take over did not give the shift back");
                main.Navigate("pos");
                Pump(400);
                if (main.Current is PosViewModel pos2 && !pos2.ShiftOpen) Errors.Add("[other shift] POS still blocked after take over");
            }, 600);

            // Scrolling follows the wheel: a small touchpad movement scrolls a little, a full notch 48 px.
            Step("wheel scroll is gentle", () =>
            {
                MainViewModel.Instance!.Navigate("items");
                Pump(800);
                var grid = Descendants<DataGrid>(Application.Current.MainWindow).FirstOrDefault(g => g.IsVisible && g.Items.Count > 0);
                var sv = grid == null ? null : Ui.FindChild<ScrollViewer>(grid);
                if (sv == null || sv.ScrollableHeight < 100) { Line("   (no list long enough to scroll)"); return; }
                sv.ScrollToTop();
                Pump(200);
                void Wheel(int delta) => sv.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.MouseWheelEvent });
                Wheel(-15); // a touchpad step
                Pump(150);
                var small = sv.VerticalOffset;
                Wheel(-120); // one wheel notch
                Pump(150);
                var notch = sv.VerticalOffset - small;
                Line($"   touchpad step scrolled {small:0.#} px, one notch {notch:0.#} px");
                if (small > 12) Errors.Add($"[wheel] a small touchpad movement scrolled {small:0} px");
                if (Math.Abs(notch - WheelScroll.PixelsPerNotch) > 2) Errors.Add($"[wheel] one notch scrolled {notch:0} px, expected {WheelScroll.PixelsPerNotch}");
                sv.ScrollToTop();
            });

            // A cashier opens Expenses: can add an expense (from cash), cannot add categories.
            Step("cashier expenses page", () =>
            {
                var admin = AppHost.Session.User;
                var cashierUser = AppHost.Users.GetUsers().First(u => u.Role == Role.Cashier);
                try
                {
                    AppHost.Session.User = cashierUser;
                    if (!AppHost.Session.Can(Core.Common.Permission.AddExpense)) Errors.Add("[cashier expenses] a cashier may not add expenses");
                    var vm = new ExpensesViewModel();
                    vm.OnActivated();
                    var view = new ExpensesView { DataContext = vm };
                    var w = new Window { Content = view, Width = 1200, Height = 700, Owner = Application.Current.MainWindow, Title = "Expenses (cashier)" };
                    w.Show();
                    Pump(600);
                    var newCat = Descendants<Button>(view).FirstOrDefault(b => b.Content as string == "New category" || b.Command == vm.NewCategoryCommand);
                    if (newCat == null || newCat.IsVisible) Errors.Add("[cashier expenses] New category button is shown to the cashier");
                    if (vm.Expenses.Any(e => e.UserId != cashierUser.Id)) Errors.Add("[cashier expenses] cashier sees other users' expenses");
                    Shot(w, "page expenses cashier");
                    w.Close();
                }
                finally { AppHost.Session.User = admin; }
            });

            // Pages with tabs / modes
            Step("sales page returns tab", () =>
            {
                main.Navigate("sales");
                if (main.Current is SalesHistoryViewModel s) s.ShowReturns = true;
            });
            Step("reports page run every report", () =>
            {
                main.Navigate("reports");
                if (main.Current is not ReportsViewModel r) return;
                foreach (var info in r.Catalog)
                {
                    _step = "reports page: " + info.Name;
                    r.Selected = info;
                    r.Item = AppHost.Catalog.GetItem(itemId);
                    r.Party = AppHost.Parties.GetParty(customerId);
                    r.RunCommand.Execute(null);
                    Pump(900);
                    if (r.Result == null) Errors.Add($"[reports page] {info.Name}: no result");
                }
            });

            var item = AppHost.Catalog.GetItem(itemId)!;
            var sale = AppHost.Sales.GetSale(saleId)!;
            // Shop layout: shelves set up once fill the shelf, row and cabin drop-downs of the item form.
            Step("shelf setup fills the drop-downs", () =>
            {
                var dlg = ShelfSetupDialog.Build(null);
                dlg.Owner = Application.Current.MainWindow;
                dlg.Show();
                Pump(400);
                var boxes = Descendants<TextBox>(dlg).Where(t => t.Name.Length > 0).ToDictionary(t => t.Name);
                boxes["NamesBox"].Text = "S1-S3, Oil rack";
                boxes["RowsBox"].Text = "3";
                boxes["CabinsBox"].Text = "4";
                Pump(300);
                Shot(dlg, "dialog set up shelves");
                Descendants<Button>(dlg).First(b => b.Name == "SaveButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(400);
                if (dlg.IsVisible) { Errors.Add("[shelf setup] the dialog did not close after Add shelves"); dlg.Close(); }
                var names = AppHost.Catalog.GetShopShelves().Select(x => x.Name).ToList();
                Line($"   layout: {string.Join(", ", names)}");
                if (!new[] { "S1", "S2", "S3", "Oil rack" }.All(names.Contains)) Errors.Add("[shelf setup] shelves were not added");

                var ed = new ItemEditorWindow(null) { Owner = Application.Current.MainWindow };
                ed.Show();
                Pump(500);
                var shelfBox = (ComboBox)ed.FindName("ShelfBox");
                var rowBox = (ComboBox)ed.FindName("RowBox");
                var cabinBox = (ComboBox)ed.FindName("CabinBox");
                Line($"   item form shelves: {shelfBox.Items.Count}");
                if (!shelfBox.Items.Cast<object>().Any(x => x?.ToString() == "S2")) Errors.Add("[shelf setup] the item form shelf list does not have S2");
                if (ed.FindName("PlaceHint") is FrameworkElement hint && hint.IsVisible) Errors.Add("[shelf setup] the 'no shelves' hint still shows");
                shelfBox.SelectedItem = shelfBox.Items.Cast<object>().First(x => x?.ToString() == "S2");
                Pump(400);
                var rows = rowBox.Items.Cast<object>().Select(x => x?.ToString()).ToList();
                var cabins = cabinBox.Items.Cast<object>().Select(x => x?.ToString()).ToList();
                Line($"   S2 rows: {string.Join(",", rows)}  cabins: {string.Join(",", cabins)}");
                if (!rows.SequenceEqual(new[] { "1", "2", "3" }) || !cabins.SequenceEqual(new[] { "1", "2", "3", "4" }))
                    Errors.Add("[shelf setup] picking shelf S2 did not fill rows 1-3 and cabins 1-4");
                rowBox.IsDropDownOpen = true;
                Pump(300);
                Shot(ed, "dialog item editor shelf lists");
                rowBox.IsDropDownOpen = false;
                ed.Close();

                var mw = Application.Current.MainWindow;
                MainViewModel.Instance!.Navigate("items");
                Pump(800);
                if (Descendants<ItemsView>(mw).FirstOrDefault()?.FindName("ShelvesTabButton") is RadioButton st && MainViewModel.Instance.Current is ItemsViewModel lvm)
                {
                    st.IsChecked = true;
                    lvm.SelectedShelf = lvm.Shelves.FirstOrDefault(sh => sh.Shelf == "S3") ?? lvm.SelectedShelf;
                    Pump(800);
                    if (!lvm.Shelves.Any(sh => sh.Shelf == "S3" && sh.Items == 0)) Errors.Add("[shelf setup] empty shelf S3 is not on the Shelves tab");
                    if (!lvm.CanEditShelf) Errors.Add("[shelf setup] Edit shelf is not offered for S3");
                    Shot(mw, "page items shelves layout");
                }
                else Errors.Add("[shelf setup] Shelves tab not found");
            });
            ShowWindow("dialog item editor (new)", () => new ItemEditorWindow(null));
            ShowWindow("dialog item editor (edit)", () => new ItemEditorWindow(itemId));
            ShowWindow("dialog item picker", () => new ItemPickerWindow("smoke"));
            ShowWindow("dialog item picker place", () => new ItemPickerWindow("spark"), w =>
            {
                if (!Descendants<LocationBadge>(w).Any(b => b.IsVisible && b.Text == "Shelf A · Row 2 · Cabin 7"))
                    Errors.Add("[item picker] LOCATION column does not show the place");
            });
            ShowWindow("dialog party picker", () => new PartyPickerWindow(PartyType.Customer));
            ShowWindow("dialog party editor customer", () => new PartyEditorWindow(PartyType.Customer, null, "New"));
            ShowWindow("dialog party editor supplier", () => new PartyEditorWindow(PartyType.Supplier, supplierId));
            ShowWindow("dialog payment", () => new PaymentWindow(250, AppHost.Parties.GetParty(customerId)));
            ShowWindow("dialog payment walk-in", () => new PaymentWindow(250, null));
            ShowWindow("dialog payment online", () => new PaymentWindow(250, AppHost.Parties.GetParty(customerId), PayMode.Online));
            ShowWindow("dialog payment split", () => new PaymentWindow(250, AppHost.Parties.GetParty(customerId), PayMode.Split));
            ShowWindow("dialog payment credit", () => new PaymentWindow(250, AppHost.Parties.GetParty(customerId), PayMode.Credit));
            ShowWindow("dialog supplier return", () => new SupplierReturnWindow());
            ShowWindow("dialog label print", () => new LabelPrintWindow(new[] { item, AppHost.Catalog.GetItem(item2)! }));
            ShowWindow("dialog stock adjustment", () => new StockAdjustmentWindow(item));
            ShowWindow("dialog purchase entry", () => new PurchaseEntryWindow());
            // Keyboard flow: scan → quantity → Enter → rate → Enter → sale price → Enter → scan; "5*code" adds five.
            // Receiving goods: give an unplaced item a place from its purchase line, save, then the put-away list.
            Step("purchase gives a place", () =>
            {
                var pw = new PurchaseEntryWindow { Owner = Application.Current.MainWindow };
                pw.Show();
                Pump(400);
                var target = AppHost.Catalog.GetItem(item2)!;
                if (target.HasLocation) Errors.Add("[purchase place] seed item already has a place");
                pw.AddForCheck(target);
                Pump(500);
                var line = pw.Lines.Single();
                var before = Descendants<LocationBadge>(pw).FirstOrDefault(b => b.IsVisible);
                Line($"   purchase line before: {(before == null ? "(no badge)" : before.Text.Length == 0 ? "Not placed" : before.Text)}");
                if (before == null || before.Text.Length != 0) Errors.Add("[purchase place] the line should show 'Not placed'");

                var dlg = PlaceDialog.Build(target.Name, null, null, null, out var result);
                dlg.Show();
                Pump(400);
                var boxes = Descendants<ComboBox>(dlg).ToDictionary(c => c.Name);
                boxes["ShelfBox"].Text = "C";
                boxes["RowBox"].Text = "1";
                boxes["CabinBox"].Text = "3";
                Pump(300);
                Shot(dlg, "dialog place in shop");
                var save = Descendants<Button>(dlg).First(b => b.Name == "SaveButton");
                save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(300);
                var place = result();
                if (place?.Text != "Shelf C · Row 1 · Cabin 3") { Errors.Add($"[purchase place] dialog returned '{place?.Text}'"); pw.Close(); return; }
                line.SetPlace(place);
                line.CostText = "50";
                Pump(500);
                var after = Descendants<LocationBadge>(pw).FirstOrDefault(b => b.IsVisible);
                Line($"   purchase line after: {after?.Text}  changed={line.PlaceChanged}");
                if (after?.Text != "Shelf C · Row 1 · Cabin 3" || !line.PlaceChanged) Errors.Add("[purchase place] the line does not show the new place");
                Shot(pw, "dialog purchase entry new place");
                string Box(string n) => (pw.FindName(n) as TextBox)?.Text ?? (pw.FindName(n) as TextBlock)?.Text ?? "?";
                // No supplier: the paid amount must follow the bill total by itself (cash purchase).
                Line($"   before save: paid={Box("PaidBox")} total={Box("TotalText")} credit={Box("CreditText")}");
                if (Box("PaidBox") != "50") Errors.Add($"[purchase place] cash purchase without supplier: paid is {Box("PaidBox")}, expected the bill total 50");
                if (pw.FindName("SaveButton") is Button sb) sb.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Pump(800);
                if (pw.IsVisible) pw.Close();
                var saved = AppHost.Catalog.GetItem(item2)!;
                Line($"   item after save: {saved.LocationText}  purchase={pw.SavedPurchaseId}");
                if (pw.SavedPurchaseId == null) { Errors.Add("[purchase place] purchase was not saved"); return; }
                if (saved.LocationText != "Shelf C · Row 1 · Cabin 3") Errors.Add($"[purchase place] item place after save is '{saved.LocationText}'");
                var putAway = AppHost.Reports.Run(actor, new ReportParameters { Kind = ReportKind.PutAwayList, PurchaseId = pw.SavedPurchaseId });
                if (putAway.Sections.FirstOrDefault()?.Title != "Shelf C") Errors.Add("[purchase place] put-away list does not start with Shelf C");
                var rw = new ReportWindow(putAway) { Owner = Application.Current.MainWindow };
                rw.Show();
                Pump(700);
                Shot(rw, "report window put-away list");
                rw.Close();
            });
            ShowWindow("purchase entry keyboard", () => new PurchaseEntryWindow(), w =>
            {
                var pw = (PurchaseEntryWindow)w;
                pw.Activate();
                void Enter(IInputElement target)
                {
                    var src = PresentationSource.FromVisual((Visual)target);
                    if (src == null) return;
                    target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                    Pump(300);
                }
                string Focused() => (Keyboard.FocusedElement as FrameworkElement)?.Name ?? Keyboard.FocusedElement?.GetType().Name ?? "nothing";
                var items = AppHost.Catalog.GetItems().Where(i => i.IsActive).Take(2).ToList();
                pw.ScanBox.Focus(); pw.ScanBox.Text = items[0].Code; Enter(pw.ScanBox);
                if (Focused() != "QtyBox") Errors.Add($"[purchase keyboard] after a scan the cursor is in {Focused()}, not the quantity box");
                if (Keyboard.FocusedElement is TextBox q)
                {
                    q.Text = "50"; Enter(q);
                    if (Focused() != "CostBox") Errors.Add($"[purchase keyboard] Enter in quantity went to {Focused()}, not the unit cost");
                    if (Keyboard.FocusedElement is TextBox c) { c.Text = "120"; Enter(c); }
                    if (Focused() != "PriceBox") Errors.Add($"[purchase keyboard] Enter in unit cost went to {Focused()}, not the sale price");
                    if (Keyboard.FocusedElement is TextBox p) Enter(p);
                    if (Focused() != "ScanBox") Errors.Add($"[purchase keyboard] Enter in sale price went to {Focused()}, not the scan box");
                }
                var l0 = pw.Lines.FirstOrDefault();
                if (l0 == null || l0.Qty != 50 || l0.Cost != 120 || l0.LineTotal != 6000)
                    Errors.Add($"[purchase keyboard] line is qty {l0?.Qty} cost {l0?.Cost} total {l0?.LineTotal}, expected 50 × 120 = 6000");
                pw.ScanBox.Focus(); pw.ScanBox.Text = "5*" + items[1].Code; Enter(pw.ScanBox);
                var l1 = pw.Lines.FirstOrDefault(l => l.Item.Id == items[1].Id);
                if (l1 == null || l1.Qty != 5) Errors.Add($"[purchase keyboard] 5*code gave qty {l1?.Qty}, expected 5");
                if (Focused() != "CostBox") Errors.Add($"[purchase keyboard] after 5*code the cursor is in {Focused()}, not the unit cost");
                pw.ScanBox.Focus(); pw.ScanBox.Text = items[0].Code; Enter(pw.ScanBox);
                if (l0 != null && l0.Qty != 51) Errors.Add($"[purchase keyboard] scanning the same item again gave qty {l0.Qty}, expected 51");
                Line($"   purchase keyboard: lines={pw.Lines.Count} first={l0?.Qty}×{l0?.Cost} second={l1?.Qty}");
            });
            ShowWindow("dialog purchase detail", () => new PurchaseDetailWindow(purchaseId));
            ShowWindow("dialog sale detail", () => new SaleDetailWindow(saleId));
            ShowWindow("dialog return without invoice", () => new ReturnWithoutInvoiceWindow());
            ShowWindow("dialog change password", () => new ChangePasswordWindow(AppHost.Session.User!.Id));

            foreach (var info in ReportCatalog.All)
            {
                var p = new ReportParameters
                {
                    Kind = info.Kind, From = DateTime.Today.AddDays(-7), To = DateTime.Today, ItemId = itemId, PartyId = customerId, AccountId = cashId
                };
                ShowWindow($"report window {info.Name}", () => new ReportWindow(AppHost.Reports.Run(actor, p)));
                Step($"report print layout {info.Name}", () =>
                {
                    var doc = PrintService.BuildReportDocument(AppHost.Reports.Run(actor, p), new Size(793, 1122));
                    var pag = ((System.Windows.Documents.IDocumentPaginatorSource)doc).DocumentPaginator;
                    pag.ComputePageCount();
                    if (pag.PageCount < 1) Errors.Add($"[{info.Name}] print layout has no pages");
                }, 50);
                Step($"report excel {info.Name}", () =>
                    ExcelExporter.Export(AppHost.Reports.Run(actor, p), "Smoke", Path.Combine(DataFolder!, $"{info.Kind}.xlsx")), 10);
            }

            ShowWindow("dialog receipt preview", () => ReceiptPreviewWindow.Build(sale, 100, false));
            Step("receipt image", () =>
            {
                var r = PrintService.BuildReceipt(sale, 72 * 96 / 25.4, 100, false);
                var paper = new Border { Background = System.Windows.Media.Brushes.White, Padding = new Thickness(14), Child = r };
                Measure(paper);
                Shot(paper, "receipt 80mm");
            }, 50);
            Step("a4 invoice image", () =>
            {
                var demoSale = AppHost.Sales.Search(DateTime.Today.AddDays(-40), DateTime.Today.AddDays(1), null)
                    .Where(x => x.CustomerId != null).OrderByDescending(x => x.Date).FirstOrDefault() ?? sale;
                var full = AppHost.Sales.GetSale(demoSale.Id)!;
                var doc = PrintService.BuildInvoiceA4(full, PrintService.A4, full.Customer != null ? 12500 : null, false);
                var pages = PrintService.RenderPages(PrintService.InvoicePaginator(doc, full), 1.5, 2);
                if (pages.Count == 0) Errors.Add("[a4 invoice] no pages");
                if (full.Lines.Count <= 8 && pages.Count > 1) Errors.Add($"[a4 invoice] {full.Lines.Count} lines took {pages.Count} pages (layout collapsed)");
                for (int i = 0; i < pages.Count; i++) SavePng(pages[i], $"invoice-a4-page{i + 1}");
            }, 50);
            Step("report print image", () =>
            {
                // First printed page of every report, to check the paper layout of each one.
                foreach (var info in ReportCatalog.All)
                {
                    var kind = info.Kind;
                    var rep = AppHost.Reports.Run(actor, new ReportParameters
                    {
                        Kind = kind, From = DateTime.Today.AddDays(-30), To = DateTime.Today, ItemId = itemId, PartyId = customerId, AccountId = cashId
                    });
                    // Same paper and orientation as a real print (wide reports go landscape).
                    var rd = new ReportDoc(rep);
                    var size = rd.Landscape ? new Size(PrintService.A4.Height, PrintService.A4.Width) : PrintService.A4;
                    var pages = PrintService.RenderPages(rd.A4(size), 1.5, 1);
                    if (pages.Count > 0) SavePng(pages[0], "report-print-" + info.Name);
                }
            }, 50);
            // ---- Payment slips, return slips, purchase slip, PDFs, thermal width ----
            string? rcvNo = null, retNo = null;
            Step("payment and return documents", () =>
            {
                var bank = AppHost.Accounts.GetAccounts().FirstOrDefault(a => !a.IsSystem);
                rcvNo = AppHost.Parties.ReceiveFromCustomer(actor, customerId, bank?.Id ?? cashId, 120, "Slip 55821").RefNo;
                var full = AppHost.Sales.GetSale(saleId)!;
                var line = full.Lines.First();
                retNo = AppHost.Sales.ReturnSale(actor, new SaleReturnRequest
                {
                    SaleId = saleId, Reason = "Wrong size",
                    Lines = { new SaleReturnLineRequest { SaleLineId = line.Id, ItemId = line.ItemId, Qty = 1 } }, RefundAccountId = cashId
                }).ReturnNo;
                foreach (var no in new[] { rcvNo, retNo, sale.InvoiceNo, AppHost.Purchases.GetPurchase(purchaseId)!.PurchaseNo })
                    if (AppHost.Documents.Find(no) == null) Errors.Add($"[documents] {no} cannot be opened");
            }, 50);
            PrintDoc VoucherDoc() => new SlipDoc(SlipModels.FromVoucher(AppHost.Documents.GetVoucher(rcvNo!)));
            PrintDoc ReturnDoc() => new SlipDoc(SlipModels.FromSaleReturn(AppHost.Sales.GetReturn(AppHost.Documents.Find(retNo)!.Id)!));
            PrintDoc PurchaseDoc() => new SlipDoc(SlipModels.FromPurchase(AppHost.Purchases.GetPurchase(purchaseId)!));
            ShowWindow("dialog payment receipt", () => DocumentPreview.Build(VoucherDoc()));
            ShowWindow("dialog return receipt", () => DocumentPreview.Build(ReturnDoc()));
            ShowWindow("dialog purchase print", () => DocumentPreview.Build(PurchaseDoc()));
            ShowWindow("dialog customer statement with links", () => new ReportWindow(AppHost.Reports.Run(actor, new ReportParameters
                { Kind = ReportKind.PartyLedger, PartyId = customerId, From = DateTime.Today.AddDays(-40), To = DateTime.Today })));
            Step("slip images", () =>
            {
                foreach (var (name, doc) in new[] { ("payment-receipt", VoucherDoc()), ("return-receipt", ReturnDoc()), ("purchase", PurchaseDoc()) })
                {
                    var paper = new Border { Background = System.Windows.Media.Brushes.White, Padding = new Thickness(14), Child = doc.Thermal(72 * 96 / 25.4) };
                    Measure(paper);
                    Shot(paper, name + " 80mm");
                    var pages = PrintService.RenderPages(doc.A4(PrintService.A4), 1.5, 2);
                    if (pages.Count != 1) Errors.Add($"[{name}] A4 slip took {pages.Count} pages");
                    if (pages.Count > 0) SavePng(pages[0], name + "-a4");
                }
            }, 50);
            Step("thermal content fits 80 mm and 58 mm", () =>
            {
                foreach (var mm in new[] { 72.0, 48.0 })
                {
                    double w = mm * 96 / 25.4;
                    foreach (var doc in new PrintDoc[] { new SaleDoc(sale, 100), VoucherDoc(), ReturnDoc(), PurchaseDoc() })
                    {
                        var el = doc.Thermal(w);
                        el.Measure(new Size(w, double.PositiveInfinity));
                        if (el.DesiredSize.Width > w + 0.5) Errors.Add($"[thermal {mm}mm] {doc.Name} is {el.DesiredSize.Width:0} wide, paper prints {w:0}");
                    }
                }
            }, 50);
            Step("pdf files", () =>
            {
                var folder = ShotsFolder ?? DataFolder!;
                var files = new List<(string File, PrintDoc Doc, bool A4)>
                {
                    ("invoice-receipt.pdf", new SaleDoc(sale, 100), false),
                    ("invoice-a4.pdf", new SaleDoc(sale, 100), true),
                    ("payment-receipt.pdf", VoucherDoc(), false),
                    ("payment-receipt-a4.pdf", VoucherDoc(), true),
                    ("return-receipt.pdf", ReturnDoc(), false),
                    ("report-sales-register.pdf", new ReportDoc(AppHost.Reports.Run(actor, new ReportParameters { Kind = ReportKind.SalesRegister, From = DateTime.Today.AddDays(-30), To = DateTime.Today })), true),
                };
                foreach (var (file, doc, a4) in files)
                {
                    var path = Path.Combine(folder, file);
                    PrintService.SavePdf(doc, a4, path);
                    var head = new byte[8];
                    using (var fs = File.OpenRead(path)) fs.Read(head, 0, 8);
                    var len = new FileInfo(path).Length;
                    if (System.Text.Encoding.ASCII.GetString(head, 0, 5) != "%PDF-" || len < 2000) Errors.Add($"[pdf] {file} is not a valid PDF ({len} bytes)");
                }
            }, 50);

            ShowWindow("dialog import", () =>
            {
                var file = Path.Combine(DataFolder!, "import-sample.xlsx");
                ImportService.CreateTemplate(file, AppHost.Session.ShopName);
                using (var wb = new ClosedXML.Excel.XLWorkbook(file))
                {
                    var ws = wb.Worksheet("Items");
                    object?[][] rows =
                    {
                        new object?[] { "NEW01", "Clutch Release Bearing (MF-375)", 2650, 2100, 12, "pcs", "Bearings & Seals", null, "5%", 4 },
                        new object?[] { null, "Diesel Pipe Banjo Bolt", 120, 80, 200, "piece", "Nuts, Bolts & Hardware", null, null, 50 },
                        new object?[] { "NEW03", "Coolant (loose)", 650, 520, 35.5, "litre", "Oils & Lubricants", null, 20, 10 },
                        new object?[] { "NEW04", "Tie Rod End", null, 900, 6 },
                        new object?[] { "NEW05", "Spark Plug", 450, 300, 2.5, "pcs" },
                    };
                    for (int r = 0; r < rows.Length; r++)
                        for (int c = 0; c < rows[r].Length; c++)
                            if (rows[r][c] != null) ws.Cell(r + 2, c + 1).Value = ClosedXML.Excel.XLCellValue.FromObject(rows[r][c]);
                    var cu = wb.Worksheet("Customers");
                    cu.Cell(2, 1).Value = "Chaudhry Farms"; cu.Cell(2, 2).Value = "0300-7788990"; cu.Cell(2, 4).Value = 75000; cu.Cell(2, 5).Value = 12000;
                    wb.Save();
                }
                var w = new ImportWindow();
                w.Loaded += (_, _) => w.LoadFile(file);
                return w;
            }, w =>
            {
                Pump(400);
                Shot(w, "dialog import (loaded)");
            });
            Step("scan receipt finds invoice", () =>
            {
                var s = AppHost.Sales.FindByInvoiceNo(sale.InvoiceNo);
                if (s?.Id != sale.Id) Errors.Add("[scan] invoice number lookup failed");
                if (AppHost.Sales.SearchByItem(itemId).All(x => x.Id != sale.Id)) Errors.Add("[scan] item search did not list the invoice");
            }, 10);
            Step("receipt layout 80mm", () => Measure(PrintService.BuildReceipt(sale, 80 * 96 / 25.4, 100, false)), 50);
            Step("receipt layout 58mm", () => Measure(PrintService.BuildReceipt(sale, 58 * 96 / 25.4, null, true)), 50);
            Step("label layout", () => Measure(PrintService.BuildLabel(item, 38, 25, true, true)), 50);
            Step("integrity check", () =>
            {
                var issues = AppHost.Integrity.Check();
                foreach (var i in issues) Errors.Add($"[integrity] {i}");
            }, 10);
            Step("backup", () => AppHost.Backup.BackupNow("smoke"), 10);
            Step("sign out and in again", () =>
            {
                // Sign-out shows the login dialog again; drive it with the new password.
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                t.Tick += (_, _) =>
                {
                    if (Find<LoginWindow>() is not { } login) return;
                    t.Stop();
                    login.UsernameBox.Text = "admin";
                    login.PasswordBox.Password = "Smoke-1234";
                    Post(() => login.SignInButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
                };
                t.Start();
                main.SignOutCommand.Execute(null);
                if (Application.Current.MainWindow is not MainWindow) Errors.Add("[sign out] main window did not come back");
            }, 1500);
        }
        catch (Exception ex)
        {
            Record(ex);
        }
        Finish();
        if (Application.Current.MainWindow is MainWindow mw) mw.SigningOut = true;
        Application.Current.Shutdown(Errors.Count == 0 ? 0 : 1);
    }

    private static readonly SortedSet<string> English = new(StringComparer.Ordinal);

    /// <summary>In Urdu mode, collects visible texts that are still English (to find missing translations).</summary>
    private static void CollectEnglish(DependencyObject d)
    {
        if (Language != "ur") return;
        if (d is TextBox or PasswordBox) return;
        if (d is TextBlock tb && tb.IsVisible && tb.Text is { Length: > 1 } t && t.Any(char.IsAsciiLetterLower) && !t.Any(c => c >= 0x600 && c <= 0x6FF))
            English.Add(t.Replace("\r", ""));
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) CollectEnglish(VisualTreeHelper.GetChild(d, i));
    }

    /// <summary>Saves a PNG of a window or element when --shots was given.</summary>
    /// <summary>Runs an action that opens dialogs and answers each one; a window nobody answers is closed and reported.</summary>
    private static void AnswerWindows(Action action, Func<Window, bool> answer)
    {
        var known = Application.Current.Windows.Cast<Window>().ToHashSet();
        var ticks = 0;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            var w = Application.Current.Windows.Cast<Window>().FirstOrDefault(x => !known.Contains(x) && x.IsVisible && x.IsLoaded);
            if (w == null) return;
            known.Add(w);
            try
            {
                if (answer(w)) return;
                Errors.Add($"[dialog] unexpected window: {w.Title}");
            }
            catch (Exception ex) { Errors.Add($"[dialog] {w.Title}: {ex.Message}"); }
            w.Close();
            if (++ticks > 5) timer.Stop();
        };
        timer.Start();
        try { action(); }
        finally { timer.Stop(); }
    }

    private static void Click(System.Windows.Controls.Button button) =>
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T t) yield return t;
            foreach (var deeper in Find<T>(child)) yield return deeper;
        }
    }

    private static void Shot(Visual? v, string name)
    {
        if (v is DependencyObject dobj) CollectEnglish(dobj);
        if (v is FrameworkElement fe0) CheckGrids(fe0, name);
        if (ShotsFolder == null || v is not FrameworkElement el) return;
        try
        {
            el.UpdateLayout();
            int w = (int)Math.Ceiling(el.ActualWidth), h = (int)Math.Ceiling(el.ActualHeight);
            if (w < 2 || h < 2) { w = (int)Math.Ceiling(el.DesiredSize.Width); h = (int)Math.Ceiling(el.DesiredSize.Height); }
            if (w < 2 || h < 2) return;
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(el);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            var file = string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? c : '-')) + ".png";
            using var fs = File.Create(Path.Combine(ShotsFolder, file));
            enc.Save(fs);
        }
        catch (Exception ex) { Line($"   shot failed {name}: {ex.Message}"); }
    }

    private static void SavePng(BitmapSource bmp, string name)
    {
        if (ShotsFolder == null) return;
        try
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(Path.Combine(ShotsFolder, string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? c : '-')) + ".png"));
            enc.Save(fs);
        }
        catch (Exception ex) { Line($"   png failed {name}: {ex.Message}"); }
    }

    private static void Measure(FrameworkElement el)
    {
        el.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        el.Arrange(new Rect(el.DesiredSize));
        if (el.DesiredSize.Height < 10) Errors.Add($"[{_step}] layout is empty");
    }

    private static readonly object FinishLock = new();
    private static bool _finished;

    public static void Finish()
    {
        lock (FinishLock)
        {
            if (_finished) return;
            _finished = true;
            Line("");
            foreach (var pr in Loc.Problems.Distinct()) Line("   LOC PROBLEM " + pr);
            if (English.Count > 0)
            {
                Line($"ENGLISH TEXT LEFT: {English.Count}");
                foreach (var t in English) Line("   EN| " + t.Replace("\n", "\\n"));
            }
            Line($"BINDING ERRORS: {BindingErrors.Distinct().Count()}");
            foreach (var b in BindingErrors.Distinct()) Line("   " + b);
            Line($"RESULT: {(Errors.Count == 0 ? "ALL PASSED" : $"{Errors.Count} ERROR(S)")}");
            foreach (var e in Errors) Line("ERROR " + e);
            try
            {
                var logs = Path.Combine(DataFolder ?? "", "Logs");
                if (Directory.Exists(logs))
                    foreach (var f in Directory.GetFiles(logs)) Line($"\n===== {Path.GetFileName(f)} =====\n{File.ReadAllText(f)}");
            }
            catch { }
            try { File.WriteAllText(_reportPath, Log.ToString()); } catch { }
        }
    }

    private sealed class BindingListener : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (message != null) BindingErrors.Add($"[{_step}] {message}");
        }
    }
}
