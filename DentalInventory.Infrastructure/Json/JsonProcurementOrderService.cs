using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

public sealed class JsonProcurementOrderService : IProcurementOrderService
{
    private readonly AppPaths _paths;
    private readonly object _lock = new();
    private List<PurchaseOrder> _orders;

    public JsonProcurementOrderService(AppPaths paths)
    {
        _paths = paths;
        _orders = JsonStore.Load(paths.OrdersFile, new List<PurchaseOrder>());
    }

    public Task<IReadOnlyList<PurchaseOrder>> GetOrdersAsync(CancellationToken ct = default)
    {
        lock (_lock) return Task.FromResult<IReadOnlyList<PurchaseOrder>>(_orders.OrderByDescending(o => o.CreatedAt).ToList());
    }

    public Task AddOrderAsync(PurchaseOrder order, CancellationToken ct = default)
    {
        lock (_lock) { _orders.Add(order); JsonStore.SaveAtomic(_paths.OrdersFile, _orders); }
        return Task.CompletedTask;
    }

    public Task UpdateOrderAsync(PurchaseOrder order, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var index = _orders.FindIndex(o => o.Id == order.Id);
            if (index >= 0) _orders[index] = order;
            JsonStore.SaveAtomic(_paths.OrdersFile, _orders);
        }
        return Task.CompletedTask;
    }
}
