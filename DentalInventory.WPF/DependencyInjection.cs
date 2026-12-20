using DentalInventory.Application.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DentalInventory.WPF;

/// <summary>
/// Registruje desktop prezentacioni sloj.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddDentalInventoryDesktop(this IServiceCollection services)
    {
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        return services;
    }
}
