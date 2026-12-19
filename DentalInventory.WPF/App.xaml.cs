using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using DentalInventory.Application.Abstractions;
using DentalInventory.Application.ViewModels;
using DentalInventory.Infrastructure.Json;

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
            _host = Host.CreateDefaultBuilder()
                .ConfigureServices((_, services) =>
                {
                    // Jedno mesto za sastavljanje aplikacije i svih njenih zavisnosti.
                    services.AddSingleton<AppPaths>();

                    services.AddSingleton<IMaterialCatalogService, JsonMaterialCatalogService>();
                    services.AddSingleton<IInventoryService, JsonInventoryService>();
                    services.AddSingleton<IBackupService, JsonBackupService>();
                    services.AddSingleton<IReceiptArchiveService, FileSystemReceiptArchiveService>();
                    services.AddSingleton<ISupplierService, JsonSupplierService>();
                    services.AddSingleton<IShadeCatalogService, JsonShadeCatalogService>();
                    services.AddSingleton<IPriceMatrixService, JsonPriceMatrixService>();
                    services.AddSingleton<IProcurementOrderService, JsonProcurementOrderService>();
                    services.AddSingleton<IReportExportService, ClosedXmlReportExportService>();

                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            await _host.StartAsync();
            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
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

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLogger.Log("WPF Dispatcher", e.Exception);
        MessageBox.Show(
            "Došlo je do neočekivane greške. Detalji su sačuvani u log datoteci.\n\n" +
            e.Exception.Message,
            "DentalInventory – greška",
            MessageBoxButton.OK,
            MessageBoxImage.Error);

        // Ne nastavljamo rad u nepoznatom stanju; korisnik može bezbedno ponovo da pokrene aplikaciju.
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
