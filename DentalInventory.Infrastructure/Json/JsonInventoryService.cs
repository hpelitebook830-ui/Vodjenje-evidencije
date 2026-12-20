using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

public sealed class JsonInventoryService : IInventoryService
{
    private readonly AppPaths _paths;
    private List<StockTransaction> _transactions;
    private readonly object _lock = new();

    public JsonInventoryService(AppPaths paths)
    {
        _paths = paths;
        _transactions = JsonStore.Load(paths.TransactionsFile, new List<StockTransaction>());
    }

    public Task<IReadOnlyList<StockTransaction>> GetTransactionsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<StockTransaction>>(_transactions.OrderByDescending(t => t.Datum).ToList());

    public Task AddTransactionAsync(StockTransaction tx, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _transactions.Add(tx);
            JsonStore.SaveAtomic(_paths.TransactionsFile, _transactions);
            return Task.CompletedTask;
        }
    }

    public Task UpdateTransactionAsync(StockTransaction tx, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var idx = _transactions.FindIndex(t => t.Id == tx.Id);
            if (idx >= 0) _transactions[idx] = tx;
            JsonStore.SaveAtomic(_paths.TransactionsFile, _transactions);
            return Task.CompletedTask;
        }
    }

    public Task DeleteTransactionAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _transactions.RemoveAll(t => t.Id == id);
            JsonStore.SaveAtomic(_paths.TransactionsFile, _transactions);
            return Task.CompletedTask;
        }
    }

    public Task<decimal> GetStockOnHandAsync(string material, string shade = "", CancellationToken ct = default)
    {
        lock (_lock)
        {
            var ulaz = _transactions.Where(t => t.Tip == TransactionType.Ulaz && t.Materijal == material && (t.Nijansa ?? "") == (shade ?? "")).Sum(t => t.Kolicina);
            var izlaz = _transactions.Where(t => t.Tip == TransactionType.Izlaz && t.Materijal == material && (t.Nijansa ?? "") == (shade ?? "")).Sum(t => t.Kolicina);
            return Task.FromResult(ulaz - izlaz);
        }
    }

    public Task PostGoodsReceiptAsync(Guid supplierId, IReadOnlyList<GoodsReceiptItem> items, string? documentRef = null, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            foreach (var item in items.Where(i => i.IsIncluded && i.ReceivedQty is > 0))
            {
                _transactions.Add(new StockTransaction { Tip = TransactionType.Ulaz, Datum = now, Materijal = item.MaterialName, Kolicina = item.ReceivedQty!.Value, Napomena = documentRef ?? string.Empty });
            }
            JsonStore.SaveAtomic(_paths.TransactionsFile, _transactions);
            return Task.CompletedTask;
        }
    }
}
