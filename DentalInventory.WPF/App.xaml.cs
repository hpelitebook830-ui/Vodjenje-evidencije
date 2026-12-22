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
            if (e.Args.Contains("--catalog-check"))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                try
                {
                    using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5179/") };
                    http.DefaultRequestHeaders.Authorization = new("Bearer", Environment.GetEnvironmentVariable("INVENTORY_TOKEN"));
                    await ServerReceiptWindow.OpenCatalog(http, null);
                    Shutdown(0);
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); Shutdown(2); }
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

    public ServerReceiptWindow(bool onlyOrders = false)
    {
        var token = Environment.GetEnvironmentVariable("INVENTORY_TOKEN");
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Nije podešen INVENTORY_TOKEN za probni server.");
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        Title = "DentalInventory 6.0 • PostgreSQL • Probni prijem";
        Width = 1050; Height = 580; MinWidth = 660; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new DockPanel { Margin = new Thickness(20) };
        var title = new TextBlock { Text = "Prijem robe · lokalni server · izmene se čuvaju u PostgreSQL bazi", FontSize = 17, Margin = new Thickness(0,0,0,15), TextWrapping = TextWrapping.Wrap };
        if (!onlyOrders && Environment.GetEnvironmentVariable("INVENTORY_CATALOG") == "1")
        {
            var catalog = new Button { Content = "Pregled stanja • Nabavka • Magacin • Katalog materijala i dobavljača", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(16, 8, 16, 8) };
            DockPanel.SetDock(catalog, Dock.Top);
            panel.Children.Add(catalog);
            catalog.Click += async (_, _) =>
            {
                if (busy) return;
                catalog.IsEnabled = false;
                busy = true;
                post.IsEnabled = false;
                try { await OpenCatalog(client, this); busy = false; await Execute(false); }
                catch (Exception ex) { MessageBox.Show(this, "Prozor nije otvoren. " + ex.Message, "Probna baza", MessageBoxButton.OK, MessageBoxImage.Warning); }
                finally { busy = false; catalog.IsEnabled = true; post.IsEnabled = rows.SelectedItem is Line { Remaining: > 0 }; }
            };
        }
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

    internal static async Task OpenCatalog(HttpClient http, Window? owner)
    {
        var catalog = await ServerCatalog.OpenAsync(http);
        if (owner != null && !owner.IsVisible) return;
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
            services.AddSingleton<IInventoryService>(stock);
            services.AddSingleton<IProcurementOrderService>(stock);
            services.AddSingleton<IPriceMatrixService>(pricing);
            using var provider = services.BuildServiceProvider();
            var main = provider.GetRequiredService<MainViewModel>();
            var sections = main.Tabs.OfType<MainSectionViewModel>();
            var overviewSection = sections.Single(t => t.Pages.OfType<StanjeViewModel>().Any());
            var purchasing = sections.Single(t => t.Pages.OfType<MatricaCenaViewModel>().Any());
            var basket = purchasing.Pages.OfType<NabavkaViewModel>().Single();
            var dialog = provider.GetRequiredService<MainWindow>();
            dialog.Title = "DentalInventory 6.0 • PostgreSQL • Probna baza";
            var section = (MainSectionViewModel)main.Tabs.Single();
            var incoming = new WarehousePage(catalog, stock, true);
            var outgoing = new WarehousePage(catalog, stock, false);
            var warehouse = new MainSectionViewModel("📦 Magacin", incoming, outgoing);
            var presenter = new FrameworkElementFactory(typeof(ContentControl));
            presenter.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(WarehousePage.View)));
            presenter.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
            presenter.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch);
            dialog.Resources[new DataTemplateKey(typeof(WarehousePage))] = new DataTemplate(typeof(WarehousePage)) { VisualTree = presenter };
            main.Tabs.Insert(0, overviewSection);
            main.Tabs.Insert(1, purchasing);
            main.Tabs.Insert(2, warehouse);
            basket.SubmitBatchAsync = async batch =>
            {
                dialog.IsEnabled = false;
                try { await stock.Place(batch); }
                finally { dialog.IsEnabled = true; }
            };
            dialog.Closing += (_, e) => { if (stock.Busy || pricing.Busy || !dialog.IsEnabled) e.Cancel = true; };
            if (owner != null)
            {
                if (!owner.IsVisible) return;
                dialog.Owner = owner;
                dialog.ShowDialog();
                return;
            }
            // Read-only startup check on the isolated Windows CI database.
            dialog.Show();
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
            main.SelectedTab = warehouse;
            foreach (var page in new[] { incoming, outgoing })
            {
                warehouse.SelectedPage = page;
                await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
                var grid = page.View.Children.OfType<DataGrid>().Single();
                var expected = page == incoming ? TransactionType.Ulaz : TransactionType.Izlaz;
                if (!grid.Items.Cast<StockTransaction>().Any() || grid.Items.Cast<StockTransaction>().Any(t => t.Tip != expected) ||
                    grid.AlternationCount != 2 || Equals(grid.RowBackground, grid.AlternatingRowBackground)) throw new InvalidDataException("Warehouse rows");
                await page.CheckCards();
                if (!page.View.IsVisible || page.View.ActualHeight < 100) throw new InvalidDataException("Warehouse layout failed.");
            }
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
    public WarehousePage(ServerCatalog catalog, PreviewStock stock, bool incoming)
    {
        this.catalog = catalog;
        this.stock = stock;
        this.incoming = incoming;
        Title = incoming ? "Prijem robe" : "Trošenje";
        View.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        View.RowDefinitions.Add(new RowDefinition());
        var top = new StackPanel();
        top.Children.Add(new TextBlock { Text = incoming ? "Ručni prijem bez narudžbine" : "Evidencija potrošnje", FontWeight = FontWeights.Bold, FontSize = 19 });
        if (incoming)
        {
            var receive = new Button { Content = "Prijem po narudžbini", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12,6,12,6) };
            top.Children.Add(receive);
            receive.Click += async (_, _) =>
            {
                if (stock.Busy || stock.Uncertain) return;
                var parent = Window.GetWindow(View);
                new ServerReceiptWindow(true) { Owner = parent }.ShowDialog();
                parent.IsEnabled = false;
                try { await stock.Load(); await ShowBalance(); }
                catch (Exception ex) { message.Text = "Ponovo otvorite magacin. " + ex.Message; }
                finally { parent.IsEnabled = true; }
            };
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
        clear.Click += async (_, _) => { history.UnselectAll(); materials.SelectedIndex = -1; quantity.Clear(); note.Clear(); cost.Clear(); message.Text = ""; await ShowBalance(); };

        var save = new Button { Content = incoming ? "Potvrdi prijem" : "Potvrdi trošenje", Padding = new Thickness(16,6,16,6),
            Background = System.Windows.Media.Brushes.SteelBlue, Foreground = System.Windows.Media.Brushes.White };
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

internal sealed class ServerMatrix : IPriceMatrixService
{
    private sealed record State(Guid Revision, List<PriceMatrixRow> Rows, List<SupplierColumn> Suppliers);
    private readonly HttpClient client;
    private readonly SemaphoreSlim writer = new(1, 1);
    private State current;
    private int pending;
    public bool Busy => pending != 0;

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
