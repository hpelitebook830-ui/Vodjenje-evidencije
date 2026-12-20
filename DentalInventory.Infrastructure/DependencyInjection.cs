using DentalInventory.Application.Abstractions;
using DentalInventory.Infrastructure.Json;
using DentalInventory.Infrastructure.Updates;
using DentalInventory.Infrastructure.Receipts;
using DentalInventory.Infrastructure.Reports;
using Microsoft.Extensions.DependencyInjection;

namespace DentalInventory.Infrastructure;

/// <summary>
/// Registruje infrastrukturu aplikacije na jednom mestu.
/// WPF i Application slojevi ne moraju da poznaju konkretne JSON implementacije.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddDentalInventoryInfrastructure(this IServiceCollection services)
    {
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
        services.AddSingleton<IUpdateService, GitHubReleaseUpdateService>();

        return services;
    }
}
