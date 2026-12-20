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
