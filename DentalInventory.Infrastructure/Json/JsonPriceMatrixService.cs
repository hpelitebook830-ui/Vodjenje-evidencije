using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

public sealed class JsonPriceMatrixService : IPriceMatrixService
{
    private readonly AppPaths _paths;
    private readonly object _lock = new();

    public JsonPriceMatrixService(AppPaths paths) => _paths = paths;

    public Task SaveDraftAsync(Guid matrixId, IEnumerable<PriceMatrixRow> rows, IEnumerable<SupplierColumn> suppliers, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var store = JsonStore.Load(_paths.PriceMatrixFile, new Dictionary<string, MatrixDraft>());
            store[matrixId.ToString()] = new MatrixDraft { Rows = rows.ToList(), Suppliers = suppliers.ToList() };
            JsonStore.SaveAtomic(_paths.PriceMatrixFile, store);
            return Task.CompletedTask;
        }
    }

    public Task<(IReadOnlyList<PriceMatrixRow>, IReadOnlyList<SupplierColumn>)> LoadDraftAsync(Guid matrixId, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var store = JsonStore.Load(_paths.PriceMatrixFile, new Dictionary<string, MatrixDraft>());
            if (store.TryGetValue(matrixId.ToString(), out var d))
                return Task.FromResult<(IReadOnlyList<PriceMatrixRow>, IReadOnlyList<SupplierColumn>)>((d.Rows, d.Suppliers));
            return Task.FromResult<(IReadOnlyList<PriceMatrixRow>, IReadOnlyList<SupplierColumn>)>((Array.Empty<PriceMatrixRow>(), Array.Empty<SupplierColumn>()));
        }
    }

    private sealed class MatrixDraft
    {
        public List<PriceMatrixRow> Rows { get; set; } = new();
        public List<SupplierColumn> Suppliers { get; set; } = new();
    }
}
