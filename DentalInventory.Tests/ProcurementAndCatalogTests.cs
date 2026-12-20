using DentalInventory.Domain;
using Xunit;
using DentalInventory.Infrastructure.Json;

namespace DentalInventory.Tests;

public sealed class ProcurementAndCatalogTests
{
    [Fact]
    public async Task PurchaseOrder_IsPersistedAndRemainingQuantityIsCorrect()
    {
        using var storage = new TemporaryStorage();
        var paths = new AppPaths(storageDir: storage.Path);
        var service = new JsonProcurementOrderService(paths);
        var order = new PurchaseOrder
        {
            OrderNumber = "TEST-001",
            SupplierName = "Test dobavljač",
            Lines =
            {
                new PurchaseOrderLine
                {
                    MaterialName = "Test materijal",
                    OrderedQty = 10m,
                    ReceivedQty = 4m,
                    UnitPrice = 125m
                }
            }
        };

        await service.AddOrderAsync(order);
        var restartedService = new JsonProcurementOrderService(paths);
        var loaded = Assert.Single(await restartedService.GetOrdersAsync());

        Assert.Equal("TEST-001", loaded.OrderNumber);
        Assert.Equal("Test dobavljač", loaded.SupplierName);
        Assert.Equal(6m, loaded.Lines[0].RemainingQty);
        Assert.Equal(125m, loaded.Lines[0].UnitPrice);
    }

    [Fact]
    public async Task DeactivatedMaterial_RemainsStoredAndInactiveAfterRestart()
    {
        using var storage = new TemporaryStorage();
        var paths = new AppPaths(storageDir: storage.Path);
        var service = new JsonMaterialCatalogService(paths);
        var groups = await service.GetGroupsAsync();
        Assert.NotEmpty(groups);
        var group = groups.First();
        var material = await service.AddMaterialAsync(new MaterialItem
        {
            Name = "Test deaktivacija",
            GroupId = group.Id,
            Unit = "kom"
        });

        await service.DeleteMaterialAsync(material.Id);

        var restartedService = new JsonMaterialCatalogService(paths);
        var stored = Assert.Single((await restartedService.GetMaterialsAsync())
            .Where(m => m.Id == material.Id));

        Assert.False(stored.IsActive);
        Assert.Equal("Test deaktivacija", stored.Name);
    }

    [Fact]
    public async Task PriceMatrixDraft_PreservesSupplierSelectionAndPrice()
    {
        using var storage = new TemporaryStorage();
        var paths = new AppPaths(storageDir: storage.Path);
        var service = new JsonPriceMatrixService(paths);
        var matrixId = Guid.NewGuid();
        var supplier = new SupplierColumn { Name = "Test dobavljač", TaxNumber = "123456789" };
        var row = new PriceMatrixRow { MaterialId = Guid.NewGuid(), PlannedQty = 3m };
        row.Offers[supplier.Id] = new SupplierOfferCell
        {
            SupplierId = supplier.Id,
            Price = 42.50m,
            IsSelected = true
        };

        await service.SaveDraftAsync(matrixId, new[] { row }, new[] { supplier });
        var restartedService = new JsonPriceMatrixService(paths);
        var (rows, suppliers) = await restartedService.LoadDraftAsync(matrixId);

        var loadedRow = Assert.Single(rows);
        var loadedSupplier = Assert.Single(suppliers);
        Assert.Equal(3m, loadedRow.PlannedQty);
        Assert.Equal("Test dobavljač", loadedSupplier.Name);
        Assert.Equal("123456789", loadedSupplier.TaxNumber);
        Assert.True(loadedRow.Offers[loadedSupplier.Id].IsSelected);
        Assert.Equal(42.50m, loadedRow.Offers[loadedSupplier.Id].Price);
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