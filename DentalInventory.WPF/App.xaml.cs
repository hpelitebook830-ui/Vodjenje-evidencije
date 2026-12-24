using DentalInventory.Domain;
using DentalInventory.Application.Abstractions;
using DentalInventory.Application.ViewModels;
using DentalInventory.Infrastructure.Json;
using System.Net.Http;
using System.Net.Http.Json;
using System.Windows.Controls;
using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DentalInventory.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DentalInventory.WPF;

public partial class App : System.Windows.Application
{
    private IHost? _host;

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            if (e.Args.Contains("--catalog-check") || (e.Args.Contains("--server-receipts") && Environment.GetEnvironmentVariable("INVENTORY_CATALOG") == "1"))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5179/") };
                    http.DefaultRequestHeaders.Authorization = new("Bearer", Environment.GetEnvironmentVariable("INVENTORY_TOKEN"));
                    await ServerReceiptWindow.OpenCatalog(http, e.Args.Contains("--catalog-check"));
                    Shutdown(0);
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); if (!e.Args.Contains("--catalog-check")) MessageBox.Show(ex.Message, "DentalInventory"); Shutdown(2); }
                return;
            }
            if (e.Args.Contains("--server-receipts"))
            {
                MainWindow = new ServerReceiptWindow();
                MainWindow.Show();
                return;
            }
            _host = Host.CreateDefaultBuilder()
                .ConfigureServices((_, services) =>
                {
                    services.AddDentalInventoryInfrastructure();
                    services.AddDentalInventoryDesktop();
                })
                .Build();

            await _host.StartAsync();
            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.ContentRendered += (_, _) => ConfirmPendingUpdate();
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            AppLogger.Log("Application startup", ex);
            MessageBox.Show(
                "DentalInventory nije mogao da se pokrene. Detalji su sačuvani u log datoteci.\n\n" + ex.Message,
                "DentalInventory – greška pri pokretanju",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _host?.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            AppLogger.Log("Application shutdown", ex);
        }
        finally
        {
            _host?.Dispose();
            base.OnExit(e);
        }
    }


    private static void ConfirmPendingUpdate()
    {
        var updaterPath = Path.Combine(AppContext.BaseDirectory, "DentalInventory.Updater.exe");
        var pendingBackup = Path.Combine(AppContext.BaseDirectory, ".update-backup");
        if (!Directory.Exists(pendingBackup) || !File.Exists(updaterPath)) return;

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = updaterPath,
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            startInfo.ArgumentList.Add("--confirm");
            startInfo.ArgumentList.Add("--target");
            startInfo.ArgumentList.Add(AppContext.BaseDirectory);
            Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            AppLogger.Log("Update confirmation", ex);
        }
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (e.Exception is CatalogWriteException error)
        {
            e.Handled = true;
            var editor = Current.Windows.OfType<MainWindow>().FirstOrDefault();
            MessageBox.Show(error.Message, "Probni katalog", MessageBoxButton.OK, MessageBoxImage.Warning);
            editor?.Close();
            return;
        }
        AppLogger.Log("WPF Dispatcher", e.Exception);
        MessageBox.Show(
            "Došlo je do neočekivane greške. Detalji su sačuvani u log datoteci.\n\n" +
            e.Exception.Message,
            "DentalInventory – greška",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = false;
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
            AppLogger.Log("AppDomain", exception);
        else
            AppLogger.Log("AppDomain", new Exception($"Unhandled exception: {e.ExceptionObject}"));
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        AppLogger.Log("Unobserved Task", e.Exception);
        e.SetObserved();
    }
}
internal sealed class ServerReceiptWindow : Window
{
    private sealed record Line(Guid Id, Guid OrderId, string Number, string Supplier, string Material, string Shade, string Unit, decimal Ordered, decimal Received, decimal Remaining)
    {
        public string ReceiptState => Remaining == 0 ? "✓ Primljeno" : Received > 0 ? "Delimično" : "Čeka prijem";
    }
    private readonly HttpClient client = new() { BaseAddress = new Uri("http://127.0.0.1:5179/"), Timeout = TimeSpan.FromSeconds(12) };
    private readonly DataGrid rows = new() { IsReadOnly = true, AutoGenerateColumns = false, SelectionMode = DataGridSelectionMode.Single, CanUserAddRows = false };
    private readonly TextBox quantity = new() { Width = 110, Margin = new Thickness(8,0,8,0) };
    private readonly Button post = new() { Content = "Potvrdi prijem", IsEnabled = false };
    private readonly Button refresh = new() { Content = "Osveži", Margin = new Thickness(12,0,0,0) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,0) };
    private bool busy;

    public ServerReceiptWindow()
    {
        var token = Environment.GetEnvironmentVariable("INVENTORY_TOKEN");
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Nije podešen INVENTORY_TOKEN za probni server.");
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        Title = "DentalInventory 6.0 • PostgreSQL • Probni prijem";
        Width = 1050; Height = 580; MinWidth = 660; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new DockPanel { Margin = new Thickness(20) };
        var title = new TextBlock { Text = "Prijem robe · lokalni server · izmene se čuvaju u PostgreSQL bazi", FontSize = 17, Margin = new Thickness(0,0,0,15), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(title, Dock.Top); panel.Children.Add(title);
        DockPanel.SetDock(status, Dock.Bottom); panel.Children.Add(status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,12,0,0) };
        actions.Children.Add(new TextBlock { Text = "Stigla količina", VerticalAlignment = VerticalAlignment.Center });
        actions.Children.Add(quantity); actions.Children.Add(post); actions.Children.Add(refresh);
        DockPanel.SetDock(actions, Dock.Bottom); panel.Children.Add(actions);
        foreach (var pair in new[] { ("Narudžbina", "Number"), ("Dobavljač", "Supplier"), ("Materijal", "Material"), ("Nijansa", "Shade"), ("JM", "Unit"), ("Naručeno", "Ordered"), ("Primljeno", "Received"), ("Preostalo", "Remaining") })
            rows.Columns.Add(new DataGridTextColumn { Header = pair.Item1, Binding = new System.Windows.Data.Binding(pair.Item2), MinWidth = 70 });
        var textStyle = new Style(typeof(TextBlock));
        var done = new DataTrigger { Binding = new System.Windows.Data.Binding("Remaining"), Value = 0m };
        done.Setters.Add(new Setter(TextBlock.BackgroundProperty, System.Windows.Media.Brushes.DarkGreen));
        done.Setters.Add(new Setter(TextBlock.ForegroundProperty, System.Windows.Media.Brushes.White));
        textStyle.Triggers.Add(done);
        rows.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new System.Windows.Data.Binding("ReceiptState"), ElementStyle = textStyle, MinWidth = 100 });
        rows.AlternationCount = 2;
        rows.AlternatingRowBackground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(232,241,250));
        rows.CanUserSortColumns = false;
        panel.Children.Add(rows); Content = panel;
        rows.SelectionChanged += (_, _) => { quantity.Clear(); post.IsEnabled = !busy && rows.SelectedItem is Line { Remaining: > 0 }; };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        Loaded += async (_, _) => await Execute(false);
        refresh.Click += async (_, _) => await Execute(false);
        post.Click += async (_, _) => await Execute(true);
        Closed += (_, _) => client.Dispose();
    }

    internal static async Task OpenCatalog(HttpClient http, bool check)
    {
        var culture = new System.Globalization.CultureInfo("sr-Latn-RS", false);
        culture.NumberFormat.NumberGroupSeparator = ".";
        culture.NumberFormat.NumberDecimalSeparator = ",";
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.CurrentCulture = culture;
        var catalog = await ServerCatalog.OpenAsync(http);

        // Other ViewModels are constructed by the shared window. Keep their local
        // services away from both the live 5.3 folder and the executable folder.
        var sandbox = Directory.CreateTempSubdirectory("DentalInventory-Catalog-").FullName;
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDentalInventoryInfrastructure();
            services.AddDentalInventoryDesktop();
            services.AddSingleton(new AppPaths(baseDir: sandbox, storageDir: sandbox));
            services.AddSingleton<IMaterialCatalogService>(catalog);
            services.AddSingleton<ISupplierService>(catalog);
            services.AddSingleton<IShadeCatalogService>(catalog);
            var stock = new PreviewStock(http, catalog);
            await stock.Load();
            var pricing = await ServerMatrix.Open(http, catalog);
        if (!check) await pricing.Recover(catalog, stock.Orders);
            services.AddSingleton<IInventoryService>(stock);
            services.AddSingleton<IProcurementOrderService>(stock);
            services.AddSingleton<IPriceMatrixService>(pricing);
            using var provider = services.BuildServiceProvider();
            var main = provider.GetRequiredService<MainViewModel>();
            var sections = main.Tabs.OfType<MainSectionViewModel>();
            var overviewSection = sections.Single(t => t.Pages.OfType<StanjeViewModel>().Any());
            var purchasing = sections.Single(t => t.Pages.OfType<MatricaCenaViewModel>().Any());
            var basket = purchasing.Pages.OfType<NabavkaViewModel>().Single();
            var section = sections.Single(t => t.Pages.OfType<KatalogViewModel>().Any());
        main.Tabs.Clear();
        main.Tabs.Add(overviewSection);
        main.Tabs.Add(purchasing);
        main.Tabs.Add(section);
        main.SelectedTab = overviewSection;
        var dialog = provider.GetRequiredService<MainWindow>();
            dialog.Language = System.Windows.Markup.XmlLanguage.GetLanguage("sr-Latn-RS");
            dialog.Title = "DentalInventory 6.0 • PostgreSQL • Probna baza";
            var incoming = new WarehousePage(catalog, stock, true);
            var outgoing = new WarehousePage(catalog, stock, false);
            purchasing.Title = "🛒 Nabavka i magacin";
            purchasing.Pages.Add(incoming);
            purchasing.Pages.Add(outgoing);
            var matrix = purchasing.Pages.OfType<MatricaCenaViewModel>().Single();
            var editor = new BasketEditor(basket, matrix);
            dialog.Resources["PreviewBasket"] = editor;
            incoming.UpdateCount();
            var presenter = new FrameworkElementFactory(typeof(ContentControl));
            presenter.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(WarehousePage.View)));
            presenter.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
            presenter.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch);
            dialog.Resources[new DataTemplateKey(typeof(WarehousePage))] = new DataTemplate(typeof(WarehousePage)) { VisualTree = presenter };


            basket.SubmitBatchAsync = async batch =>
            {
                dialog.IsEnabled = false;
                try
                {
                    editor.ValidateDraft();
                    var repeated = batch.SelectMany(o => o.Lines).Where(line => stock.Orders.SelectMany(o => o.Lines).Any(old =>
                        old.RemainingQty > 0 && old.MaterialId == line.MaterialId && string.Equals(old.Shade ?? "", line.Shade ?? "", StringComparison.OrdinalIgnoreCase)))
                        .Select(line => $"{line.MaterialName} {line.Shade}".Trim()).Distinct().ToArray();
                    if (repeated.Length > 0 && MessageBox.Show("Već čekamo isporuku za\n" + string.Join("\n", repeated) + "\nIpak kreirati novu porudžbinu?",
                        "Moguća dupla nabavka", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                        throw new InvalidOperationException("Porudžbina nije kreirana. Stavke su ostale u korpi.");
                    await stock.Place(batch);
                    _ = dialog.Dispatcher.InvokeAsync(() =>
                    {
                        incoming.ShowOrders(batch.Select(order => order.Id));
                        purchasing.SelectedPage = incoming;
                    });
                }
                finally { dialog.IsEnabled = true; }
            };
            dialog.Closing += (_, e) => { if (stock.Busy || pricing.Busy || !dialog.IsEnabled) e.Cancel = true; };
        if (!check)
        {
                System.Windows.Application.Current.MainWindow = dialog;
                dialog.ShowDialog();
                return;
            }
            // Read-only startup check on the isolated Windows CI database.
            dialog.Show();
            await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            
            static bool VisiblePreviewControl(DependencyObject node, Guid? material = null)
        {
            if (material == null && node is DataGrid { IsVisible: true, DataContext: StanjeViewModel }) return true;
            if (material != null && node is ComboBox { IsVisible: true, SelectedItem: MaterialItem active } && active.Id == material) return true;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
                if (VisiblePreviewControl(System.Windows.Media.VisualTreeHelper.GetChild(node, i), material)) return true;
            return false;
        }
        if (!VisiblePreviewControl(dialog)) throw new InvalidDataException("Stock grid missing on first render");
        main.SelectedTab = section;
        await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        var vm = (KatalogViewModel)section.SelectedPage!;
            if (main.SelectedTab != section || vm.Groups.Single().Name != "Група" || vm.Materials.Single().IsActive ||
                vm.Suppliers.Single().TaxNumber != "012345678" || vm.Shades.Single().Name != "A2")
                throw new InvalidDataException("Unexpected WPF catalog.");
            var toggle = (Button)dialog.FindName("SidebarToggleButton");
            foreach (var direction in new[] { "‹", "›" })
            {
                if (!Equals(toggle.Content, direction) || !toggle.RenderTransform.Value.IsIdentity) throw new InvalidDataException("Sidebar direction");
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            main.SelectedTab = purchasing;
            await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            main.SelectedTab = overviewSection;
            await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            if (await stock.GetStockOnHandAsync("Četkice") != 4 || await stock.GetStockOnHandAsync("Рукавице", (await stock.GetTransactionsAsync()).First(t => t.Materijal == "Рукавице").Nijansa) != 6)
                throw new InvalidDataException("Unexpected ledger balance.");
            if (purchasing.Pages.Count != 4) throw new InvalidDataException("Procurement navigation");
            main.SelectedTab = purchasing;
            purchasing.SelectedPage = basket;
            await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            if (!editor.IsVisible) throw new InvalidDataException("Missing basket");
            editor.CheckRows();
            foreach (var page in new[] { incoming, outgoing })
            {
                purchasing.SelectedPage = page;
                if (page == incoming)
                {
                    await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
                    if (!incoming.View.Children.OfType<DockPanel>().Single().IsVisible || incoming.OrderCount == 0) throw new InvalidDataException("Missing order overview");
                    incoming.Manual(true);
                }
                await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
                var grid = page.View.Children.OfType<DataGrid>().Single();
                var expected = page == incoming ? TransactionType.Ulaz : TransactionType.Izlaz;
                if (!grid.Items.Cast<StockTransaction>().Any() || grid.Items.Cast<StockTransaction>().Any(t => t.Tip != expected) ||
                    grid.AlternationCount != 2 || Equals(grid.RowBackground, grid.AlternatingRowBackground)) throw new InvalidDataException("Warehouse rows");
                await page.CheckCards();
                if (!page.View.IsVisible || page.View.ActualHeight < 100) throw new InvalidDataException("Warehouse layout failed.");
            }
            // Exercise the real matrix template with a detached, active catalog row.
        var sample = (await catalog.GetMaterialsAsync()).Single();
        sample.IsActive = true;
        sample.GroupId = (await catalog.GetGroupsAsync()).Single().Id;
        var vendor = (await catalog.GetSuppliersAsync()).Single();
        var testRow = new PriceMatrixRow { MaterialId = sample.Id, GroupId = sample.GroupId };
        testRow.Offers[vendor.Id] = new SupplierOfferCell { SupplierId = vendor.Id, Price = 12.5m, IsSelected = true };
        using var fake = new HttpClient(new MatrixFixture(
            new { Revision = Guid.NewGuid(), Groups = await catalog.GetGroupsAsync(), Materials = new[] { sample }, Suppliers = new[] { vendor }, Shades = await catalog.GetShadesAsync() },
            new { Revision = Guid.NewGuid(), Rows = new[] { testRow }, Suppliers = new[] { vendor } })) { BaseAddress = http.BaseAddress };
        var detached = await ServerCatalog.OpenAsync(fake);
        var probe = new MatricaCenaViewModel(detached, detached, detached, await ServerMatrix.Open(fake, detached), stock);
        purchasing.Pages.Add(probe);
        purchasing.SelectedPage = probe;
        for (int pass = 0; pass < 2; pass++)
        {
            main.SelectedTab = purchasing;
            await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            await probe.RefreshAsync();
            await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            var restored = probe.Redovi.Single();
            if (!VisiblePreviewControl(dialog, sample.Id) || restored.Materijal?.Id != sample.Id || restored.Grupa?.Id != sample.GroupId ||
                restored.Celije.Single().Cena != 12.5m || !restored.Celije.Single().Izabrano)
                throw new InvalidDataException("Matrix changed on navigation");
            main.SelectedTab = overviewSection;
            await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
        }
        purchasing.SelectedPage = matrix;
        purchasing.Pages.Remove(probe);
        dialog.Close();
        }
        finally
        {
            try { Directory.Delete(sandbox, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private async Task Execute(bool submit)
    {
        if (busy) return;
        busy = true;
        post.IsEnabled = refresh.IsEnabled = rows.IsEnabled = quantity.IsEnabled = false;
        var saved = false;
        try
        {
            if (submit)
            {
                if (rows.SelectedItem is not Line line || !decimal.TryParse(quantity.Text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount <= 0 || amount > line.Remaining)
                {
                    status.Text = "Unesi pozitivnu količinu do preostale naručene količine.";
                    return;
                }
                if (MessageBox.Show(this, $"Potvrđuješ prijem {amount} {line.Unit} za {line.Material} {line.Shade} ({line.Number}, {line.Supplier})?\nPreostalo posle prijema: {line.Remaining - amount} {line.Unit}", "Prijem u PostgreSQL", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                using var result = await client.PostAsJsonAsync("receipts", new { RequestId = Guid.NewGuid(), line.OrderId, LineId = line.Id, Quantity = amount, ExpectedReceived = line.Received });
                if (result.StatusCode != System.Net.HttpStatusCode.Conflict) { result.EnsureSuccessStatusCode(); saved = true; }
            }
            var selectedId = (rows.SelectedItem as Line)?.Id;
            rows.ItemsSource = null;
            var list = await client.GetFromJsonAsync<Line[]>("orders") ?? throw new InvalidDataException();
            rows.ItemsSource = list;
            rows.SelectedItem = list.FirstOrDefault(x => x.Id == selectedId);
            if (rows.SelectedItem != null) rows.ScrollIntoView(rows.SelectedItem);
            status.Text = saved ? "Prijem je sačuvan na serveru." : submit ? "Stanje je promenjeno. Proveri osvežene količine." : $"Broj stavki: {list.Length}. Izaberi stavku za prijem.";
        }
        catch (Exception)
        {
            rows.ItemsSource = null;
            status.Text = saved ? "Prijem je sačuvan. Osveži prikaz." : submit ? "Ishod nije potvrđen. Osveži stanje pre ponovnog prijema." : "Veza nije uspela. Proveri lokalni server i pristupni ključ.";
        }
        finally
        {
            busy = false;
            refresh.IsEnabled = rows.IsEnabled = quantity.IsEnabled = true;
            post.IsEnabled = rows.SelectedItem is Line { Remaining: > 0 };
        }
    }
}

// The receipt window owns the only authenticated client. Load one coherent
// working set when opening its modal child, then append confirmed rows only.
internal sealed class PreviewStock(HttpClient client, ServerCatalog catalog) : IInventoryService, IProcurementOrderService
{
    private sealed record Row(Guid Id, Guid? LineId, string Material, string Shade, string Unit, decimal Delta, decimal Value, string Date, string? Details);
    private sealed record Line(Guid Id, Guid OrderId, Guid MaterialId, string Number, string Supplier, string Material, string Shade, string Unit, decimal Ordered, decimal Received, decimal Price);
    private readonly List<StockTransaction> ledger = new();
    private readonly List<PurchaseOrder> orders = new();
    public bool Busy { get; private set; }
    public bool Uncertain { get; private set; }

    public IReadOnlyList<PurchaseOrder> Orders => orders;
    public async Task Receive(PurchaseOrder order, PurchaseOrderLine? line = null, decimal amount = 0)
    {
        if (Busy || Uncertain || (line != null && (amount <= 0 || amount > line.RemainingQty))) throw new InvalidOperationException("Proverite količinu i osvežite podatke.");
        Busy = true;
        try
        {
            using var result = line == null
                ? await client.PostAsJsonAsync("receipts/all", order.Lines.Where(l => l.RemainingQty > 0).Select(l => new { RequestId = Guid.NewGuid(), OrderId = order.Id, LineId = l.Id, Quantity = l.RemainingQty, ExpectedReceived = l.ReceivedQty }).ToArray())
                : await client.PostAsJsonAsync("receipts", new { RequestId = Guid.NewGuid(), OrderId = order.Id, LineId = line.Id, Quantity = amount, ExpectedReceived = line.ReceivedQty });
            if (result.StatusCode == System.Net.HttpStatusCode.Conflict || result.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                await Load();
                throw new InvalidOperationException("Prijem odbijen. Proverite preostalu količinu.");
            }
            result.EnsureSuccessStatusCode();
            await Load();
        }
        catch (InvalidOperationException) { throw; }
        catch { Uncertain = true; throw new InvalidOperationException("Proverite prijem nakon ponovnog pokretanja pre novog unosa."); }
        finally { Busy = false; }
    }

    public async Task Place(IReadOnlyList<PurchaseOrder> batch)
    {
        if (Busy || Uncertain) throw new InvalidOperationException("Otvorite ponovo i proverite narudžbine.");
        Busy = true;
        try
        {
            using var result = await client.PostAsJsonAsync("orders", batch);
            if (result.StatusCode == System.Net.HttpStatusCode.Conflict) throw new InvalidOperationException("Narudžbina već postoji. Proverite spisak.");
            if (result.StatusCode == System.Net.HttpStatusCode.BadRequest) throw new InvalidOperationException("Proverite materijale, dobavljače i količine.");
            result.EnsureSuccessStatusCode();
            orders.AddRange(batch);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
        {
            Uncertain = true;
            throw new InvalidOperationException("Upis nije potvrđen. Ponovo otvorite program i proverite narudžbine pre ponavljanja.", error);
        }
        finally { Busy = false; }
    }

    public async Task Load()
    {
        var materials = await catalog.GetMaterialsAsync();
        var lines = await client.GetFromJsonAsync<Line[]>("orders") ?? throw new InvalidDataException();
        var rows = await client.GetFromJsonAsync<Row[]>("movements") ?? throw new InvalidDataException();
        orders.Clear();
        ledger.Clear();
        foreach (var group in lines.GroupBy(l => l.OrderId))
        {
            var order = new PurchaseOrder { Id = group.Key, OrderNumber = group.First().Number, SupplierName = group.First().Supplier };
            foreach (var line in group)
            {
                var item = materials.FirstOrDefault(m => m.Id == line.MaterialId) ?? materials.FirstOrDefault(m => m.Name == line.Material && (m.Shade ?? "") == line.Shade);
                order.Lines.Add(new PurchaseOrderLine { Id = line.Id, MaterialId = line.MaterialId, Category = item?.GroupName ?? "",
                    MaterialName = line.Material, Shade = line.Shade, Unit = line.Unit, OrderedQty = line.Ordered, ReceivedQty = line.Received, UnitPrice = line.Price });
            }
            if (order.Lines.All(l => l.RemainingQty == 0)) order.Status = "Zatvorena";
            orders.Add(order);
        }
        foreach (var row in rows.OrderByDescending(r => r.Date))
        {
            var line = lines.FirstOrDefault(l => l.Id == row.LineId);
            ledger.Add(row.Details != null ? System.Text.Json.JsonSerializer.Deserialize<StockTransaction>(row.Details)!
                : new StockTransaction { Id = row.Id, Materijal = row.Material, Nijansa = row.Shade, Jedinica = row.Unit,
                    Tip = row.Delta < 0 ? TransactionType.Izlaz : TransactionType.Ulaz, Kolicina = Math.Abs(row.Delta),
                    Cena = row.Value, CenaPoJedinici = row.Delta > 0 ? row.Value / row.Delta : 0, Datum = row.Date, Dobavljac = line?.Supplier ?? "" });
        }
    }
    public Task<IReadOnlyList<PurchaseOrder>> GetOrdersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PurchaseOrder>>(orders);
    public Task<IReadOnlyList<StockTransaction>> GetTransactionsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<StockTransaction>>(ledger);
    public Task<decimal> GetStockOnHandAsync(string material, string shade = "", CancellationToken ct = default) =>
        Task.FromResult(ledger.Where(t => t.Materijal == material && t.Nijansa == shade).Sum(t => t.EfekatNaStanje));
    public async Task AddTransactionAsync(StockTransaction tx, CancellationToken ct = default)
    {
        if (Busy || Uncertain) throw new InvalidOperationException("Zatvorite prozor i proverite stanje.");
        Busy = true;
        try
        {
            using var result = await client.PostAsJsonAsync("warehouse", tx, ct);
            if (result.StatusCode == System.Net.HttpStatusCode.Conflict) throw new InvalidOperationException("Nedovoljna zaliha ili promenjeno stanje. Proverite unos.");
            if (result.StatusCode == System.Net.HttpStatusCode.BadRequest) throw new InvalidOperationException("Proverite materijal, nijansu, jedinicu i dobavljača.");
            result.EnsureSuccessStatusCode();
            ledger.Insert(0, tx);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Uncertain = true;
            throw new InvalidOperationException("Ishod nije potvrđen. Ponovo otvorite prozor i proverite istoriju pre ponavljanja.", ex);
        }
        finally { Busy = false; }
    }
    public Task UpdateTransactionAsync(StockTransaction tx, CancellationToken ct = default) => throw new NotSupportedException();
    public Task DeleteTransactionAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();
    public Task PostGoodsReceiptAsync(Guid supplierId, IReadOnlyList<GoodsReceiptItem> items, string? documentRef = null, CancellationToken ct = default) => throw new NotSupportedException();
    public Task AddOrderAsync(PurchaseOrder order, CancellationToken ct = default) => throw new NotSupportedException();
    public Task UpdateOrderAsync(PurchaseOrder order, CancellationToken ct = default) => throw new NotSupportedException();
}

internal sealed class WarehousePage : TabViewModelBase
{
    public Grid View { get; } = new() { Margin = new Thickness(12) };
    private readonly ComboBox materials = new() { DisplayMemberPath = "DisplayName", IsTextSearchEnabled = true, MinWidth = 200 };
    private readonly ComboBox suppliers = new() { DisplayMemberPath = "Name", MinWidth = 145 };
    private readonly TextBox quantity = new() { Width = 96 };
    private readonly TextBox note = new() { MinWidth = 140 };
    private readonly TextBox cost = new() { Width = 110 };
    private readonly TextBlock balance = new() { FontWeight = FontWeights.SemiBold };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,12) };
    private readonly DataGrid history = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column };
    private readonly ServerCatalog catalog;
    private readonly PreviewStock stock;
    private readonly bool incoming;
    private readonly DockPanel orderPanel = new();
    private readonly TextBlock notice = SupplyUi.Label("", true);
    private HashSet<Guid> recent = new();
    private int filter = 3;
    private static readonly string[] States = ["Čekamo isporuku", "Delimično primljeno", "Kompletno primljeno", "Sve porudžbine"];
    private static int StateOf(PurchaseOrder order) => order.Lines.All(l => l.RemainingQty <= 0) ? 2 : order.Lines.Any(l => l.ReceivedQty > 0) ? 1 : 0;
    internal int OrderCount => stock.Orders.Count;
    internal void UpdateCount() => Title = $"📦 Prijem robe  ({stock.Orders.Count(o => StateOf(o) != 2)})";
    internal void Manual(bool enabled)
    {
        foreach (UIElement child in View.Children)
            child.Visibility = (child == orderPanel) == enabled ? Visibility.Collapsed : Visibility.Visible;
    }
    internal void ShowOrders(IEnumerable<Guid> ids)
    {
        filter = 3;
        recent = ids.ToHashSet();
        notice.Text = recent.Count == 0 ? "" : $"Kreirano porudžbina • {recent.Count}. Zalihe se ažuriraju pri prijemu.";
        Manual(false);
        RenderOrders();
    }
    private void RenderOrders()
    {
        UpdateCount();
        orderPanel.Children.Clear();
        var menu = new WrapPanel();
        DockPanel.SetDock(menu, Dock.Top);
        orderPanel.Children.Add(menu);
        foreach (int index in Enumerable.Range(0, States.Length))
        {
            var count = stock.Orders.Count(order => index == 3 || StateOf(order) == index);
            var button = SupplyUi.Action($"{(filter == index ? "✓ " : "")}{States[index]} · {count}");
            Palette.Paint(button, index switch { 0 => Palette.Warning, 1 => Palette.Primary, 2 => Palette.Success, _ => Palette.Neutral });
            button.Click += (_, _) => { filter = index; notice.Text = ""; RenderOrders(); };
            menu.Children.Add(button);
        }
        var manual = SupplyUi.Action("+ Ručni prijem i istorija");
        manual.Click += async (_, _) => { Manual(true); await ShowBalance(); };
        menu.Children.Add(manual);
        DockPanel.SetDock(notice, Dock.Top);
        orderPanel.Children.Add(notice);
        var list = new StackPanel();
        orderPanel.Children.Add(SupplyUi.Scroll(list));
        var groups = stock.Orders.Where(order => filter == 3 || StateOf(order) == filter)
            .OrderByDescending(order => recent.Contains(order.Id)).ThenByDescending(order => order.OrderNumber).GroupBy(order => order.SupplierName);
        int color = 0;
        foreach (var group in groups)
        {
            var panel = SupplyUi.Supplier(list, SupplyUi.Label($"{group.Key}   •   Porudžbine ({group.Count()})   •   {group.SelectMany(o => o.Lines).Sum(l => l.UnitPrice * l.OrderedQty):N2} din", true), group.Key);
            color++;
            foreach (var order in group)
            {
                var date = order.OrderNumber.Split('-');
                string day = date.Length > 1 && DateTime.TryParseExact(date[1], "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed) ? parsed.ToString("dd.MM.yyyy.") + "   •   " : "";
                var lines = new StackPanel();
                string shortId = date.Length == 4 && date[0] == "N" ? $"{date[2]}-{date[3]}" : order.OrderNumber;
                var caption = SupplyUi.Label($"{day}{shortId}   •   {States[StateOf(order)]}   •   {order.Lines.Sum(l => l.OrderedQty * l.UnitPrice):N2} din", true);
                caption.ToolTip = order.OrderNumber;
                panel.Children.Add(new Expander { IsExpanded = StateOf(order) != 2, Header = caption, Content = lines });
                if (StateOf(order) != 2)
                {
                    var all = SupplyUi.Action("Primi sve");
                    all.IsEnabled = !stock.Uncertain;
                    lines.Children.Add(all);
                    all.Click += async (_, _) =>
                    {
                        var owner = Window.GetWindow(View);
                        var details = string.Join("\n", order.Lines.Where(l => l.RemainingQty > 0).Select(l => $"{l.MaterialName} {l.Shade}   •   {l.RemainingQty:0.####} {l.Unit}"));
                        if (MessageBox.Show(owner, $"{order.SupplierName} • {order.OrderNumber}\nPrimiti sve preostale količine?\n{details}", "Primi sve", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                        owner.IsEnabled = false;
                        try
                        {
                            await stock.Receive(order);
                            notice.Text = $"Kompletno primljeno • {order.SupplierName} • {shortId}";
                            if (filter != 3) filter = 2;
                            await ShowBalance();
                        }
                        catch (Exception ex) { notice.Text = ex.Message; }
                        finally { owner.IsEnabled = true; RenderOrders(); }
                    };
                }
                SupplyUi.Row(lines, new[] { "Materijal / nijansa", "Naručeno", "Primljeno", "Preostalo", "Jed. cena (din)", "Stiglo", "Prijem" }.Select(s => SupplyUi.Label(s,true)).ToArray());
                foreach (var line in order.Lines)
                {
                    var amount = SupplyUi.Input("");
                    var save = SupplyUi.Action("Potvrdi");
                    amount.IsEnabled = save.IsEnabled = line.RemainingQty > 0 && !stock.Uncertain;
                    save.Click += async (_, _) =>
                    {
                        if (!Number(amount.Text, out var qty) || qty <= 0 || qty > line.RemainingQty)
                        { notice.Text = $"Unesite pozitivnu količinu do {line.RemainingQty} {line.Unit}."; amount.Focus(); return; }
                        var owner = Window.GetWindow(View);
                        if (MessageBox.Show(owner, $"Primiti {qty} {line.Unit} • {line.MaterialName} {line.Shade} • {order.SupplierName} • {order.OrderNumber}?", "Prijem robe", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                        owner.IsEnabled = false;
                        try
                        {
                            await stock.Receive(order, line, qty);
                            notice.Text = $"Primljeno {qty} {line.Unit} • {line.MaterialName}. Preostalo {line.RemainingQty - qty} {line.Unit}.";
                            if (filter != 3) filter = StateOf(stock.Orders.Single(o => o.Id == order.Id));
                            await ShowBalance();
                        }
                        catch (Exception ex) { notice.Text = ex.Message; }
                        finally { owner.IsEnabled = true; RenderOrders(); }
                    };
                    SupplyUi.Row(lines, SupplyUi.Label($"{line.MaterialName} {line.Shade} ({line.Unit})"), SupplyUi.Label($"{line.OrderedQty:0.####}"), SupplyUi.Label($"{line.ReceivedQty:0.####}"), SupplyUi.Label($"{line.RemainingQty:0.####}",true), SupplyUi.Label($"{line.UnitPrice:N2}"), amount, save);
                }
            }
        }
        if (color == 0) list.Children.Add(SupplyUi.Label("Nema porudžbina za izabrani filter."));
    }
    public WarehousePage(ServerCatalog catalog, PreviewStock stock, bool incoming)
    {
        this.catalog = catalog;
        this.stock = stock;
        this.incoming = incoming;
        Title = incoming ? "📦 Prijem robe" : "📤 Trošenje";
        View.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        View.RowDefinitions.Add(new RowDefinition());
        var top = new StackPanel();
        top.Children.Add(new TextBlock { Text = incoming ? "Ručni prijem bez narudžbine" : "Evidencija potrošnje", FontWeight = FontWeights.Bold, FontSize = 19 });
        if (incoming)
        {
            var back = SupplyUi.Action("‹ Pregled porudžbina");
            back.Click += (_, _) => ShowOrders([]);
            top.Children.Insert(0, back);
        }
        top.Children.Add(context);
        top.Children.Add(Summary());
        var fields = new WrapPanel();
        void Field(string name, Control control)
        {
            var group = new StackPanel { Margin = new Thickness(0,12,12,6) };
            group.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0,0,0,4) });
            control.MinHeight = 34;
            group.Children.Add(control);
            fields.Children.Add(group);
        }
        Field("Materijal i nijansa", materials);
        if (incoming) Field("Dobavljač", suppliers);
        Field("Količina", quantity);
        if (incoming) Field("Ukupna cena", cost);
        if (!incoming) Field("Prosek • dana", period);
        Field("Napomena", note);
        var clear = new Button { Content = "Poništi filter", Padding = new Thickness(10,5,10,5) };
        Palette.Paint(clear, Palette.Neutral);
        clear.Click += async (_, _) => { history.UnselectAll(); materials.SelectedIndex = -1; quantity.Clear(); note.Clear(); cost.Clear(); message.Text = ""; await ShowBalance(); };

        var save = new Button { Content = incoming ? "Potvrdi prijem" : "Potvrdi trošenje", Padding = new Thickness(16,6,16,6),
            Background = Palette.Primary, Foreground = System.Windows.Media.Brushes.White };
        Field("", save);
        top.Children.Add(fields);
        top.Children.Add(balance);
        top.Children.Add(message);
        var heading = new DockPanel { Margin = new Thickness(0,0,0,8) };
        DockPanel.SetDock(clear, Dock.Right);
        heading.Children.Add(clear);
        heading.Children.Add(new TextBlock { Text = incoming ? "Istorija prijema" : "Istorija trošenja", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Bold });
        top.Children.Add(heading);
        View.Children.Add(top);
        var columns = new List<(string Title, string Path)> { ("Datum", "Datum"), ("Materijal", "Materijal"), ("Nijansa", "Nijansa"), (incoming ? "Primljeno" : "Potrošeno", "Kolicina"), ("JM", "Jedinica") };
        if (incoming) columns.AddRange([("Dobavljač", "Dobavljac"), ("Jed. cena", "CenaPoJedinici"), ("Ukupna cena", "Cena")]);
        columns.Add(("Napomena", "Napomena"));
        var text = new Style(typeof(TextBlock));
        text.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(10, 4, 10, 4)));
        text.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        foreach (var (title, path) in columns)
        {
            var binding = new System.Windows.Data.Binding(path);
            if (path == "Datum") binding.Converter = new LocalDate();
            if (path == "Kolicina") binding.StringFormat = incoming ? "+0.####" : "−0.####";
            if (path is "Cena" or "CenaPoJedinici") binding.StringFormat = "N2";
            history.Columns.Add(new DataGridTextColumn { Header = title, Binding = binding, ElementStyle = text, MinWidth = 74,
                Width = path is "Materijal" or "Napomena" ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto });
        }
        Grid.SetRow(history, 1);
        View.Children.Add(history);
        if (incoming)
        {
            Grid.SetRowSpan(orderPanel, 2);
            View.Children.Add(orderPanel);
            ShowOrders([]);
        }
        history.SelectionChanged += async (_, _) => { if (materials.SelectedItem == null) await ShowBalance(); };
        materials.SelectionChanged += async (_, _) => { message.Text = ""; await ShowBalance(); };
        quantity.TextChanged += async (_, _) => await ShowBalance();
        period.SelectionChanged += async (_, _) => await ShowBalance();
        save.Click += async (_, _) =>
        {
            if (stock.Busy || stock.Uncertain) return;
            fields.IsEnabled = clear.IsEnabled = false;
            try { await Post(); }
            catch (Exception ex) { message.Text = ex.Message; }
            finally { fields.IsEnabled = clear.IsEnabled = !stock.Uncertain; }
        };
    }
    private readonly TextBlock[] values = Enumerable.Range(0, 4).Select(_ => new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }).ToArray();
    private readonly ComboBox period = new() { ItemsSource = new[] { 30, 60, 90 }, SelectedIndex = 0, MinWidth = 80 };
    private FrameworkElement Summary()
    {
        var panel = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = 4, Margin = new Thickness(0,12,0,4) };
        string[] labels = incoming ? ["Trenutno stanje", "Poslednji prijem", "Poručeno • čekamo", "Nakon prijema"]
            : ["Trenutno stanje", "Poslednja potrošnja", "Dnevni prosek", "Zaliha za približno"];
        for (int i = 0; i < labels.Length; i++)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = labels[i], Margin = new Thickness(0,0,0,5) });
            content.Children.Add(values[i]);
            var card = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0,0,10,0), Child = content };
            card.SetResourceReference(Border.BackgroundProperty, "ThemeTableAlternateBrush");
            panel.Children.Add(card);
        }
        return panel;
    }
    private sealed class LocalDate : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type type, object parameter, System.Globalization.CultureInfo culture) =>
            value is string raw && DateTime.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var date)
                ? date.ToString("dd.MM.yyyy. HH:mm") : value;
        public object ConvertBack(object value, Type type, object parameter, System.Globalization.CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
    }
    private static DateTime When(StockTransaction t) => DateTime.TryParse(t.Datum, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var time) ? time : DateTime.MinValue;
    private readonly TextBlock context = new() { Margin = new Thickness(0,8,0,0), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private static bool Matches(MaterialItem item, StockTransaction row) => item.Name == row.Materijal && (item.Shade ?? "") == (row.Nijansa ?? "") && item.Unit == row.Jedinica;
    // Called only by --catalog-check against the isolated restart fixture.
    internal async Task CheckCards()
    {
        if (materials.SelectedItem != null || values.Any(v => v.Text is "—" or "" or "Nema podataka"))
            throw new InvalidDataException("Missing initial cards");
        var row = history.Items.Cast<StockTransaction>().Single(t => t.Materijal == "Četkice");
        history.SelectedItem = row;
        await ShowBalance();
        if (values[0].Text != $"4 {row.Jedinica}" || !values[1].Text.StartsWith(incoming ? "10 " : "6 ") ||
            !context.Text.Contains(row.Materijal) || materials.SelectedItem != null)
            throw new InvalidDataException("Incorrect history card context");
        history.UnselectAll();
    }
    private async Task ShowBalance()
    {
        var selected = materials.SelectedItem as MaterialItem;
        var type = incoming ? TransactionType.Ulaz : TransactionType.Izlaz;
        var ledger = await stock.GetTransactionsAsync();
        var rows = ledger.Where(t => t.Tip == type && (selected == null || Matches(selected, t)))
            .OrderByDescending(When).ToArray();
        if (history.ItemsSource is not StockTransaction[] previous || !previous.SequenceEqual(rows)) history.ItemsSource = rows;

        // The card context never selects a posting target or narrows the all-material history.
        var focus = history.SelectedItem as StockTransaction ?? rows.FirstOrDefault() ?? ledger.OrderByDescending(When).FirstOrDefault();
        var item = selected;
        if (item == null && focus != null)
        {
            item = (await catalog.GetMaterialsAsync()).FirstOrDefault(m => Matches(m, focus))
                ?? new MaterialItem { Id = Guid.Empty, Name = focus.Materijal, Shade = focus.Nijansa, Unit = focus.Jedinica };
        }
        context.Text = item == null ? "Izaberite materijal" : selected != null ? item.DisplayName :
            (history.SelectedItem == null ? "Poslednji promet • " : "Izabrani red • ") + item.DisplayName;
        balance.Text = selected == null ? "Za novi unos izaberite materijal u polju iznad." : "";
        foreach (var text in values) text.Text = "Nema podataka";
        if (item == null) return;
        var data = rows.Where(t => Matches(item, t)).ToArray();
        var amount = ledger.Where(t => Matches(item, t)).Sum(t => t.EfekatNaStanje);
        string Unit(decimal n) => $"{n:0.####} {item.Unit}";
        values[0].Text = Unit(amount);
        values[1].Text = incoming ? "Nema prijema" : "Nema potrošnje";
        if (data.FirstOrDefault() is { } last) values[1].Text = Unit(last.Kolicina) + (When(last) == DateTime.MinValue ? "" : $"  •  {When(last):dd.MM.yyyy.}");
        var valid = Number(quantity.Text, out var n) && n > 0 && selected != null;
        if (incoming)
        {
            var pending = (await stock.GetOrdersAsync()).Where(o => o.Status != "Zatvorena").SelectMany(o => o.Lines)
                .Where(l => ((item.Id != Guid.Empty && l.MaterialId == item.Id) || (l.MaterialId == Guid.Empty && l.MaterialName == item.Name)) && l.Shade == (item.Shade ?? "") && l.Unit == item.Unit).Sum(l => l.RemainingQty);
            values[2].Text = Unit(pending);
            values[3].Text = string.IsNullOrWhiteSpace(quantity.Text) ? Unit(amount) : selected == null ? "Izaberite materijal" : "Proverite količinu";
            if (valid && n <= decimal.MaxValue - Math.Max(0m, amount)) values[3].Text = Unit(amount + n);
            return;
        }
        int days = period.SelectedItem is int selectedDays ? selectedDays : 30;
        var from = DateTime.Today.AddDays(1 - days);
        var used = data.Where(t => When(t) >= from && When(t) < DateTime.Today.AddDays(1)).ToArray();
        var avg = used.Sum(t => t.Kolicina) / days;
        values[2].Text = Unit(avg) + "/dan";
        if (avg > 0 && used.Select(t => When(t).Date).Distinct().Count() >= 2)
            values[3].Text = $"{Math.Max(0d, (double)amount / (double)avg):0.#} dana";
        else values[3].Text = "Nedovoljno podataka";
        if (valid && n > amount) balance.Text = "Nema dovoljno materijala na stanju.";
        else if (valid && amount - n < item.MinStockLevel) balance.Text = "Posle trošenja zaliha će biti ispod minimuma.";
    }
    public override async Task RefreshAsync()
    {
        if (incoming) RenderOrders();
        history.UnselectAll();
        materials.ItemsSource = (await catalog.GetMaterialsAsync()).Where(m => m.IsActive).ToArray();
        suppliers.ItemsSource = await catalog.GetSuppliersAsync();
        message.Text = quantity.Text = note.Text = cost.Text = "";
        await ShowBalance();
    }
    private static bool Number(string value, out decimal n) => decimal.TryParse(value.Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out n);
    private async Task Post()
    {
        if (materials.SelectedItem is not MaterialItem item || !Number(quantity.Text, out var qty) || qty <= 0)
        { message.Text = "Izaberite materijal i unesite pozitivnu količinu."; return; }
        var supplier = suppliers.SelectedItem as SupplierColumn;
        decimal price = 0;
        if (incoming && (supplier == null || (!string.IsNullOrWhiteSpace(cost.Text) && !Number(cost.Text, out price))))
        { message.Text = "Izaberite dobavljača i proverite ukupnu cenu."; return; }
        var tx = new StockTransaction { Datum = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fffffff"), Tip = incoming ? TransactionType.Ulaz : TransactionType.Izlaz, Materijal = item.Name,
            Nijansa = item.Shade ?? "", Jedinica = item.Unit, Kategorija = item.GroupName, Kolicina = qty,
            Dobavljac = incoming ? supplier!.Name : "", Cena = price, CenaPoJedinici = price / qty, Napomena = note.Text.Trim() };
        await stock.AddTransactionAsync(tx);
        quantity.Text = note.Text = cost.Text = "";
        await ShowBalance();
        message.Text = $"Sačuvano • {tx.Tip} • {item.DisplayName} • {qty} {item.Unit}";
    }
}

internal sealed class MatrixFixture(object catalog, object matrix) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.Method != HttpMethod.Get) throw new InvalidOperationException("Fixture is read only");
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        { Content = JsonContent.Create(request.RequestUri!.AbsolutePath == "/catalog" ? catalog : matrix) });
    }
}

internal sealed class ServerMatrix : IPriceMatrixService
{
    private sealed record State(Guid Revision, List<PriceMatrixRow> Rows, List<SupplierColumn> Suppliers);
    private readonly HttpClient client;
    private readonly SemaphoreSlim writer = new(1, 1);
    private State current;
    private int pending;
    public bool Busy => pending != 0;

    internal async Task Recover(ServerCatalog catalog, IReadOnlyList<PurchaseOrder> orders)
    {
        var items = (await catalog.GetMaterialsAsync()).Where(m => m.IsActive).OrderBy(m => m.DisplayName).ToArray();
        var json = System.Text.Json.JsonSerializer.Serialize(current);
        var copy = System.Text.Json.JsonSerializer.Deserialize<State>(json)!;
        var missing = copy.Rows.Where(r => !items.Any(m => m.Id == r.MaterialId) &&
            r.Offers.Values.Any(v => v.Price.HasValue || v.IsSelected)).ToArray();
        if (missing.Length == 0 || items.Length == 0) return;
        List<PriceMatrixRow> archive;
        try { archive = await client.GetFromJsonAsync<List<PriceMatrixRow>>("matrix/original") ?? new(); }
        catch (HttpRequestException) { archive = new(); }
        var panel = new StackPanel { Margin = new Thickness(18) };
        var window = new Window { Title = "Provera cena bez materijala", Width = 760, Height = 520,
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = new ScrollViewer { Content = panel } };
        panel.Children.Add(new TextBlock { Text = "Cene su sačuvane. Za svaki red izaberite materijal ili proverite predlog. ✓ označava izabranog dobavljača. Pre upisa pravimo rezervnu kopiju matrice.", TextWrapping = TextWrapping.Wrap });
        var picks = new List<ComboBox>();
        foreach (var row in missing)
        {
            var offers = row.Offers.Values.Where(v => v.Price.HasValue || v.IsSelected).ToArray();
            var ids = archive.Where(old => old.MaterialId.HasValue && offers.Any(v => v.Price > 0) &&
                offers.All(v => old.Offers.TryGetValue(v.SupplierId, out var cell) && cell.Price == v.Price) &&
                old.Offers.Values.Count(v => v.Price.HasValue) == offers.Count(v => v.Price.HasValue))
                .Select(old => old.MaterialId).Distinct().ToArray();
            var suggestion = ids.Length == 1 ? items.FirstOrDefault(m => m.Id == ids[0]) : null;
            var hint = suggestion == null ? "Izaberite materijal iz liste ▼" : "Proverite predlog iz kopije 5.3";
            var selected = offers.Where(v => v.IsSelected && v.Price > 0).ToArray();
            if (suggestion == null && selected.Length == 1)
            {
                var chosen = selected[0];
                var name = copy.Suppliers.FirstOrDefault(s => s.Id == chosen.SupplierId)?.Name;
                var matches = orders.Where(order => !string.IsNullOrWhiteSpace(name) && order.SupplierName == name)
                    .SelectMany(order => order.Lines).Where(line => line.OrderedQty > 0 &&
                        (line.UnitPrice == chosen.Price || line.UnitPrice * line.OrderedQty == chosen.Price))
                    .Select(line => line.MaterialId).Distinct().ToArray();
                if (matches.Length == 1) suggestion = items.FirstOrDefault(m => m.Id == matches[0]);
                if (suggestion != null) hint = "Proverite predlog prema dobavljaču i ceni iz porudžbine";
            }
            var summary = string.Join("   •   ", offers.OrderByDescending(v => v.IsSelected).Select(v => (v.IsSelected ? "✓ " : "") +
                (copy.Suppliers.FirstOrDefault(s => s.Id == v.SupplierId)?.Name ?? v.SupplierId.ToString()) + $" {v.Price:0.00}"));
            panel.Children.Add(new TextBlock { Text = $"Red {copy.Rows.IndexOf(row)+1}   {summary}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,16,0,5) });
            panel.Children.Add(new TextBlock { Text = hint, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,4,0,6) });
            var pick = new ComboBox { ItemsSource = items, DisplayMemberPath = nameof(MaterialItem.DisplayName), SelectedItem = suggestion, MinHeight = 36 };
            picks.Add(pick);
            panel.Children.Add(pick);
        }
        var save = new Button { Content = "Potvrdi povezivanje i sačuvaj", Margin = new Thickness(0,20,0,8) };
        save.Click += (_, _) => {
            if (picks.Any(p => p.SelectedItem == null)) { MessageBox.Show(window, "Izaberite materijal za svaki prikazani red."); return; }
            window.DialogResult = true;
        };
        panel.Children.Add(save);
        panel.Children.Add(new Button { Content = "Preskoči bez izmene", IsCancel = true });
        if (window.ShowDialog() != true) return;
        for (int i = 0; i < missing.Length; i++)
        {
            var item = (MaterialItem)picks[i].SelectedItem;
            missing[i].MaterialId = item.Id;
            missing[i].GroupId = item.GroupId;
        }
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DentalInventory6-Preview", "backup");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, $"matrix-{Guid.NewGuid():N}.json"), json);
        await SaveDraftAsync(Guid.Empty, copy.Rows, copy.Suppliers);
    }

    private ServerMatrix(HttpClient http, State state) { client = http; current = state; }

    public static async Task<ServerMatrix> Open(HttpClient http, ServerCatalog catalog)
    {
        var state = await http.GetFromJsonAsync<State>("matrix") ?? throw new InvalidDataException();
        var suppliers = await catalog.GetSuppliersAsync();
        foreach (var supplier in suppliers)
        {
            var index = state.Suppliers.FindIndex(s => s.Id == supplier.Id);
            if (index < 0) state.Suppliers.Add(supplier);
            else state.Suppliers[index] = supplier;
        }
        return new ServerMatrix(http, state);
    }

    public Task<(IReadOnlyList<PriceMatrixRow>, IReadOnlyList<SupplierColumn>)> LoadDraftAsync(Guid matrixId, CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<PriceMatrixRow>, IReadOnlyList<SupplierColumn>)>((current.Rows, current.Suppliers));

    public async Task SaveDraftAsync(Guid matrixId, IEnumerable<PriceMatrixRow> rows, IEnumerable<SupplierColumn> suppliers, CancellationToken ct = default)
    {
        var snapshot = new State(Guid.Empty, rows.ToList(), System.Text.Json.JsonSerializer.Deserialize<List<SupplierColumn>>(
            System.Text.Json.JsonSerializer.Serialize(suppliers))!);
        pending++;
        try
        {
            await writer.WaitAsync(ct);
            try
            {
                using var response = await client.PutAsJsonAsync("matrix", snapshot with { Revision = current.Revision }, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
                    throw new InvalidOperationException("Matrica je izmenjena. Ponovo otvorite prozor pre nastavka.");
                response.EnsureSuccessStatusCode();
                current = snapshot with { Revision = await response.Content.ReadFromJsonAsync<Guid>(ct) };
            }
            finally { writer.Release(); }
        }
        finally { pending--; }
    }
}
public sealed class Palette : System.Windows.Data.IValueConverter
{
    private static System.Windows.Media.SolidColorBrush Brush(byte r, byte g, byte b, byte alpha = 255)
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(alpha,r,g,b));
        brush.Freeze();
        return brush;
    }
    public static System.Windows.Media.Brush Primary { get; } = Brush(25,102,157);
    public static System.Windows.Media.Brush Success { get; } = Brush(36,117,67);
    public static System.Windows.Media.Brush Warning { get; } = Brush(172,79,6);
    public static System.Windows.Media.Brush Danger { get; } = Brush(183,44,50);
    public static System.Windows.Media.Brush Analysis { get; } = Brush(105,70,165);
    public static System.Windows.Media.Brush Neutral { get; } = Brush(81,100,117);
    private static readonly System.Windows.Media.Brush[] Tints = [Brush(71,153,236,42), Brush(143,112,226,42), Brush(237,179,49,46), Brush(54,175,119,42), Brush(217,99,150,40), Brush(52,176,189,44), Brush(236,126,55,42), Brush(154,179,50,46)];
    public static System.Windows.Media.Brush Supplier(string? name)
    {
        var key = (name ?? "").Trim().ToUpperInvariant();
        int slot = key switch { "DENTAL MEDICAL" => 0, "DENTAL DEPOT" => 1, "GOLD DENTAL" => 2, "MEDDENT" => 3,
            _ => key.Aggregate(17, (hash,c) => unchecked(hash * 31 + c)) & int.MaxValue };
        return Tints[slot % Tints.Length];
    }
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        if (value is CenaCelija cell) return Supplier(cell.Parent?.Parent?.Suppliers.FirstOrDefault(s => s.Supplier.Id == cell.SupplierId)?.Name);
        return Supplier(value as string);
    }
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
    public static void Paint(Button button, System.Windows.Media.Brush color)
    {
        button.Background = color;
        button.Foreground = System.Windows.Media.Brushes.White;
        button.BorderThickness = new Thickness(0);
    }
}

internal static class SupplyUi
{
    public static Button Action(string label)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10,5,10,5), Margin = new Thickness(2,3,6,3) };
        Palette.Paint(button, label switch { "✕" => Palette.Danger, "Sačuvaj" => Palette.Success, "‹ Pregled porudžbina" => Palette.Neutral, _ => Palette.Primary });
        return button;
    }
    public static TextBlock Label(string text, bool bold = false)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(6,5,6,5), VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextBrush");
        return label;
    }
    public static StackPanel Supplier(StackPanel host, TextBlock header, string name)
    {
        var body = new StackPanel();
        var tint = Palette.Supplier(name);
        host.Children.Add(new Border { CornerRadius = new CornerRadius(11), Margin = new Thickness(0,4,0,8), Background = tint, Padding = new Thickness(8),
            Child = new Expander { Header = header, IsExpanded = true, Content = body } });
        return body;
    }
    public static void Row(StackPanel host, params FrameworkElement[] cells)
    {
        var grid = new Grid { MinWidth = 715, Margin = new Thickness(0,1,0,1), Background = host.Children.Count % 2 == 0 ?
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(23,104,135,172)) : System.Windows.Media.Brushes.Transparent };
        for (int i = 0; i < cells.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? 2.2 : 1, GridUnitType.Star) });
            if (i > 0 && cells[i] is TextBlock text) text.TextAlignment = TextAlignment.Center;
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        host.Children.Add(grid);
    }
    public static TextBox Input(string value)
    {
        var field = new TextBox { Text = value, Margin = new Thickness(4), Padding = new Thickness(6,4,6,4), VerticalContentAlignment = VerticalAlignment.Center,
            BorderBrush = System.Windows.Media.Brushes.SteelBlue, Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(28,88,170,243)) };
        field.GotKeyboardFocus += (_, _) => field.SelectAll();
        field.PreviewMouseLeftButtonDown += (_, e) => { if (!field.IsKeyboardFocusWithin) { e.Handled = true; field.Focus(); } };
        field.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; field.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next)); } };
        return field;
    }
    public static ScrollViewer Scroll(StackPanel list) => new() { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
}

internal sealed class BasketEditor : DockPanel
{
    private readonly NabavkaViewModel basket;
    private readonly MatricaCenaViewModel matrix;
    private readonly StackPanel list = new();
    private readonly TextBlock total = SupplyUi.Label("", true);
    private readonly Dictionary<StockTransaction, (string Qty, string Price)> invalid = new();
    private static bool Parse(string text, out decimal n) => decimal.TryParse(text.Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out n) && n >= 0 && n <= 1_000_000_000m;
    public BasketEditor(NabavkaViewModel basket, MatricaCenaViewModel matrix)
    {
        this.basket = basket;
        this.matrix = matrix;
        SetDock(total, Dock.Top);
        Children.Add(total);
        Children.Add(SupplyUi.Scroll(list));
        basket.Basket.CollectionChanged += (_, _) => Render();

        Loaded += (_, _) => Render();
        Render();
    }
    internal void CheckRows()
    {
        var draft = new StockTransaction { Dobavljac = "Test", Materijal = "Проба", Kolicina = 2, CenaPoJedinici = 3 };
        basket.Basket.Add(new BasketItem { Draft = draft });
        var group = (StackPanel)((Expander)((Border)list.Children[0]).Child).Content;
        var fields = ((Grid)group.Children[1]).Children.OfType<TextBox>().ToArray();
        fields[0].Text = "10";
        if (draft.CenaPoJedinici != 3 || draft.Cena != 30) throw new InvalidDataException("Quantity changed unit price");
        fields[1].Text = "12,50";
        if (draft.Cena != 125m || draft.CenaPoJedinici != 12.5m) throw new InvalidDataException("Inline price edit");
        fields[0].Text = "100";
        if (draft.Cena != 1250m || draft.CenaPoJedinici != 12.5m || !total.Text.Contains("1.250,00")) throw new InvalidDataException("Serbian monetary total");
        fields[0].Text = "-1";
        if (invalid.Count != 1) throw new InvalidDataException("Quantity validation");
        basket.Basket.Clear();
    }
    public void ValidateDraft()
    {
        if (invalid.Count != 0) throw new InvalidOperationException("Proverite označena polja količine i cene.");
    }
    private void Render()
    {
        list.Children.Clear();
        foreach (var draft in invalid.Keys.Where(d => !basket.Basket.Any(b => ReferenceEquals(b.Draft, d))).ToArray()) invalid.Remove(draft);
        total.Text = basket.Basket.Count == 0 ? "Izaberite ponude u Poređenju cena ili dodajte stavku iznad." : "";
        foreach (var group in basket.Basket.GroupBy(b => b.Draft.Dobavljac))
        {
            var header = SupplyUi.Label("",true);
            var panel = SupplyUi.Supplier(list,header,group.Key);
            SupplyUi.Row(panel, new[] { "Materijal / nijansa", "Količina", "Jed. cena (din)", "Iznos (din)", "Matrica", "Ukloni" }.Select(s => SupplyUi.Label(s,true)).ToArray());
            foreach (var item in group)
            {
                var d = item.Draft;
                var bad = invalid.TryGetValue(d, out var raw);
                var qty = SupplyUi.Input(bad ? raw.Qty : d.Kolicina.ToString());
                var price = SupplyUi.Input(bad ? raw.Price : d.CenaPoJedinici.ToString());
                var sum = SupplyUi.Label("");
                var remove = SupplyUi.Action("✕");
                remove.Command = basket.UkloniStavkuCommand;
                remove.CommandParameter = item;
                var sync = SupplyUi.Action("Sačuvaj");
                sync.ToolTip = "Upiši cenu u odgovarajuću ponudu u matrici";
                CenaCelija? Offer()
                {
                    var supplier = matrix.Suppliers.Where(s => s.Name == d.Dobavljac).ToArray();
                    if (supplier.Length != 1) return null;
                    var offers = matrix.Redovi.Where(r => r.Materijal?.Id == item.MaterialId && (r.SelektovanaNijansa?.Name ?? r.Materijal?.Shade ?? "") == (d.Nijansa ?? ""))
                        .SelectMany(r => r.Celije).Where(c => c.SupplierId == supplier[0].Supplier.Id).ToArray();
                    return offers.Length == 1 ? offers[0] : null;
                }
                void Update()
                {
                    bool q = Parse(qty.Text, out var amount) && amount > 0;
                    bool c = Parse(price.Text, out var unit);
                    qty.BorderBrush = q ? System.Windows.Media.Brushes.SteelBlue : System.Windows.Media.Brushes.IndianRed;
                    price.BorderBrush = c ? System.Windows.Media.Brushes.SteelBlue : System.Windows.Media.Brushes.IndianRed;
                    if (q && c)
                    {
                        invalid.Remove(d);
                        d.Kolicina = amount;
                        d.CenaPoJedinici = unit;
                        d.Cena = amount * unit;
                        sum.Text = d.Cena.ToString("N2");
                    }
                    else { invalid[d] = (qty.Text, price.Text); sum.Text = "—"; }
                    sync.IsEnabled = c && unit > 0 && Offer() is { } offer && offer.Cena != unit;
                    var subtotal = group.Any(b => invalid.ContainsKey(b.Draft)) ? "—" : $"{group.Sum(b => b.Draft.Kolicina * b.Draft.CenaPoJedinici):N2} din";
                    header.Text = $"{group.Key}   •   Stavke ({group.Count()})   •   {subtotal}";
                    total.Text = invalid.Count == 0 ? $"Ukupno za sve dobavljače   •   {basket.Basket.Sum(b => b.Draft.Kolicina * b.Draft.CenaPoJedinici):N2} din" : "Unesite pozitivne količine i ispravne cene.";
                }
                sync.Click += (_, _) =>
                {
                    if (Offer() is { } cell && Parse(price.Text, out var unit) && unit > 0 &&
                        MessageBox.Show(Window.GetWindow(this), $"Upisati {unit} din u matricu za {d.Materijal} {d.Nijansa} • {d.Dobavljac}?", "Cena dobavljača", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    { cell.Cena = unit; Update(); }
                };
                qty.TextChanged += (_, _) => Update();
                price.TextChanged += (_, _) => Update();
                sync.IsTabStop = remove.IsTabStop = false;
                SupplyUi.Row(panel, SupplyUi.Label($"{d.Materijal} {d.Nijansa} ({d.Jedinica})"), qty, price, sum, sync, remove);
                Update();
            }
        }
    }
}
