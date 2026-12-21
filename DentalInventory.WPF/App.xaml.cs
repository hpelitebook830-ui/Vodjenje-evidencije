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
        if (Environment.GetEnvironmentVariable("INVENTORY_CATALOG") == "1")
        {
            var catalog = new Button { Content = "Katalog materijala i dobavljača", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(16, 8, 16, 8) };
            DockPanel.SetDock(catalog, Dock.Top);
            panel.Children.Add(catalog);
            catalog.Click += async (_, _) =>
            {
                catalog.IsEnabled = false;
                try { await OpenCatalog(client, this); }
                catch (Exception ex) { MessageBox.Show(this, "Katalog nije otvoren. " + ex.Message, "Probna baza", MessageBoxButton.OK, MessageBoxImage.Warning); }
                finally { catalog.IsEnabled = true; }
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
        rows.CanUserSortColumns = false;
        panel.Children.Add(rows); Content = panel;
        rows.SelectionChanged += (_, _) => { quantity.Clear(); post.IsEnabled = !busy && rows.SelectedItem is Line { Remaining: > 0 }; };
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
            using var provider = services.BuildServiceProvider();
            var dialog = provider.GetRequiredService<MainWindow>();
            if (owner != null)
            {
                dialog.Owner = owner;
                dialog.ShowDialog();
                return;
            }
            // Read-only startup check on the isolated Windows CI database.
            dialog.Show();
            await dialog.Dispatcher.InvokeAsync(() => dialog.UpdateLayout(), DispatcherPriority.ApplicationIdle);
            var main = (MainViewModel)dialog.DataContext;
            var section = (MainSectionViewModel)main.Tabs.Single();
            var vm = (KatalogViewModel)section.SelectedPage!;
            if (main.SelectedTab != section || vm.Groups.Single().Name != "Група" || vm.Materials.Single().IsActive ||
                vm.Suppliers.Single().TaxNumber != "012345678" || vm.Shades.Single().Name != "A2")
                throw new InvalidDataException("Unexpected WPF catalog.");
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
