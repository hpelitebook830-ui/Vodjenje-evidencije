using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

public sealed class JsonSupplierService : ISupplierService
{
    private readonly AppPaths _paths;
    private List<SupplierColumn> _suppliers;
    private readonly object _lock = new();

    public JsonSupplierService(AppPaths paths)
    {
        _paths = paths;
        var file = paths.SuppliersFile;
        _suppliers = JsonStore.Load(file, new List<SupplierColumn>());
        if (_suppliers.Count == 0)
        {
            _suppliers = new List<SupplierColumn>
            {
                new() { Name = "Neodent", SortOrder = 1 },
                new() { Name = "Dental Medical", SortOrder = 2 },
                new() { Name = "Gold Dental", SortOrder = 3 },
                new() { Name = "Dental Depot", SortOrder = 4 },
                new() { Name = "MedDent", SortOrder = 5 }
            };
            JsonStore.SaveAtomic(file, _suppliers);
        }
    }

    public Task<IReadOnlyList<SupplierColumn>> GetSuppliersAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<SupplierColumn>>(_suppliers.OrderBy(s => s.Name).ToList());

    public Task<SupplierColumn> AddSupplierAsync(string name, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var s = new SupplierColumn { Name = name, SortOrder = _suppliers.Count + 1 };
            _suppliers.Add(s);
            JsonStore.SaveAtomic(_paths.SuppliersFile, _suppliers);
            return Task.FromResult(s);
        }
    }

    public Task UpdateSupplierAsync(SupplierColumn supplier, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var idx = _suppliers.FindIndex(s => s.Id == supplier.Id);
            if (idx >= 0) _suppliers[idx] = supplier;
            JsonStore.SaveAtomic(_paths.SuppliersFile, _suppliers);
            return Task.CompletedTask;
        }
    }

    public Task DeleteSupplierAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _suppliers.RemoveAll(s => s.Id == id);
            JsonStore.SaveAtomic(_paths.SuppliersFile, _suppliers);
            return Task.CompletedTask;
        }
    }
}
