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
        services.AddTransient<MatricaCenaViewModel>();
        services.AddTransient<PocetnaViewModel>();
        services.AddTransient<StanjeViewModel>();
        services.AddTransient<PrijemRobeViewModel>();
        services.AddTransient<TrosenjeViewModel>();
        services.AddTransient<KatalogViewModel>();
        services.AddTransient<NabavkaViewModel>();
        services.AddTransient<IstorijaViewModel>();

        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        return services;
    }
}
