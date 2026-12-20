using DentalInventory.Domain;
using Xunit;
using DentalInventory.Infrastructure.Json;

namespace DentalInventory.Tests;

public sealed class InventoryPersistenceTests
{
    [Fact]
    public async Task StockBalance_IsCalculatedAndSurvivesServiceRestart()
    {
        using var storage = new TemporaryStorage();
        var paths = new AppPaths(storageDir: storage.Path);
        var service = new JsonInventoryService(paths);

        await service.AddTransactionAsync(new StockTransaction
        {
            Tip = TransactionType.Ulaz,
            Materijal = "Test kompozit",
            Nijansa = "A2",
            Kolicina = 12m
        });
        await service.AddTransactionAsync(new StockTransaction
        {
            Tip = TransactionType.Izlaz,
            Materijal = "Test kompozit",
            Nijansa = "A2",
            Kolicina = 3m
        });

        Assert.Equal(9m, await service.GetStockOnHandAsync("Test kompozit", "A2"));

        var restartedService = new JsonInventoryService(paths);
        Assert.Equal(9m, await restartedService.GetStockOnHandAsync("Test kompozit", "A2"));
    }

    [Fact]
    public async Task GoodsReceipt_OnlyPostsIncludedPositiveQuantities()
    {
        using var storage = new TemporaryStorage();
        var paths = new AppPaths(storageDir: storage.Path);
        var service = new JsonInventoryService(paths);
        var items = new[]
        {
            new GoodsReceiptItem { MaterialName = "Materijal A", ReceivedQty = 4m, IsIncluded = true },
            new GoodsReceiptItem { MaterialName = "Materijal B", ReceivedQty = 7m, IsIncluded = false },
            new GoodsReceiptItem { MaterialName = "Materijal C", ReceivedQty = 0m, IsIncluded = true },
            new GoodsReceiptItem { MaterialName = "Materijal D", ReceivedQty = null, IsIncluded = true }
        };

        await service.PostGoodsReceiptAsync(Guid.NewGuid(), items, "TEST-PRIJEM");

        Assert.Equal(4m, await service.GetStockOnHandAsync("Materijal A"));
        Assert.Equal(0m, await service.GetStockOnHandAsync("Materijal B"));
        Assert.Equal(0m, await service.GetStockOnHandAsync("Materijal C"));
        Assert.Equal(0m, await service.GetStockOnHandAsync("Materijal D"));

        var restartedService = new JsonInventoryService(paths);
        Assert.Equal(4m, await restartedService.GetStockOnHandAsync("Materijal A"));
        Assert.Single((await restartedService.GetTransactionsAsync()).Where(t => t.Napomena == "TEST-PRIJEM"));
    }

    private sealed class TemporaryStorage : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "DentalInventory.Tests", Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}