using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Infrastructure.Json;

// ─────────── Katalog ───────────

public sealed class JsonMaterialCatalogService : IMaterialCatalogService
{
    private readonly AppPaths _paths;
    private List<MaterialGroup> _groups;
    private List<MaterialItem> _materials;
    private readonly object _lock = new();

    public JsonMaterialCatalogService(AppPaths paths)
    {
        _paths = paths;
        _groups = JsonStore.Load(paths.GroupsFile, new List<MaterialGroup>());
        _materials = JsonStore.Load(paths.CatalogFile, new List<MaterialItem>());

        if (_groups.Count == 0)
        {
            _groups = SeedData.DefaultGroups
                .Select((g, i) => new MaterialGroup { Name = g.Name, DefaultUnit = g.Unit, SortOrder = i })
                .ToList();
            JsonStore.SaveAtomic(paths.GroupsFile, _groups);
        }

        if (_materials.Count == 0)
        {
            _materials = SeedData.DefaultMaterials
                .Select(m =>
                {
                    var g = _groups.First(x => x.Name == m.Group);
                    return new MaterialItem { Name = m.Name, GroupId = g.Id, Unit = m.Unit, MinStockLevel = m.MinStock };
                })
                .ToList();
            JsonStore.SaveAtomic(paths.CatalogFile, _materials);
        }

        // Popunjavamo GroupName za svaki materijal
        PopulateGroupNames();
    }

    private void PopulateGroupNames()
    {
        var dict = _groups.ToDictionary(g => g.Id, g => g.Name);
        foreach (var m in _materials)
        {
            m.GroupName = dict.TryGetValue(m.GroupId, out var name) ? name : "Nepoznato";
        }
    }

    // Grupe sortirane abecedno
    public Task<IReadOnlyList<MaterialGroup>> GetGroupsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialGroup>>(_groups.OrderBy(g => g.Name).ToList());

    // Materijali sortirani po nazivu
    public Task<IReadOnlyList<MaterialItem>> GetMaterialsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialItem>>(_materials.OrderBy(m => m.Name).ToList());

    public Task<IReadOnlyList<MaterialItem>> GetMaterialsForGroupAsync(Guid groupId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MaterialItem>>(_materials.Where(m => m.GroupId == groupId).OrderBy(m => m.Name).ToList());

    public Task<MaterialGroup> AddGroupAsync(string name, string defaultUnit, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var g = new MaterialGroup { Name = name, DefaultUnit = defaultUnit, SortOrder = _groups.Count };
            _groups.Add(g);
            JsonStore.SaveAtomic(_paths.GroupsFile, _groups);
            return Task.FromResult(g);
        }
    }

    public Task UpdateGroupAsync(MaterialGroup group, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var idx = _groups.FindIndex(g => g.Id == group.Id);
            if (idx >= 0) _groups[idx] = group;
            JsonStore.SaveAtomic(_paths.GroupsFile, _groups);
            PopulateGroupNames();
            return Task.CompletedTask;
        }
    }

    public Task<MaterialItem> AddMaterialAsync(MaterialItem item, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _materials.Add(item);
            JsonStore.SaveAtomic(_paths.CatalogFile, _materials);
            PopulateGroupNames();
            return Task.FromResult(item);
        }
    }

    public Task UpdateMaterialAsync(MaterialItem item, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var idx = _materials.FindIndex(m => m.Id == item.Id);
            if (idx >= 0) _materials[idx] = item;
            JsonStore.SaveAtomic(_paths.CatalogFile, _materials);
            PopulateGroupNames();
            return Task.CompletedTask;
        }
    }

    public Task DeleteMaterialAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var item = _materials.FirstOrDefault(m => m.Id == id);
            if (item == null || !item.IsActive) return Task.CompletedTask;
            item.IsActive = false;
            JsonStore.SaveAtomic(_paths.CatalogFile, _materials);
            return Task.CompletedTask;
        }
    }

    public Task DeleteGroupAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _groups.RemoveAll(g => g.Id == id);
            JsonStore.SaveAtomic(_paths.GroupsFile, _groups);
            PopulateGroupNames();
            return Task.CompletedTask;
        }
    }

    public Task<bool> GroupHasShadesAsync(Guid groupId, CancellationToken ct = default)
    {
        var g = _groups.FirstOrDefault(x => x.Id == groupId);
        return Task.FromResult(g is not null && SeedData.GroupsWithShades.Contains(g.Name));
    }
}

// ─────────── Nijanse ───────────

public sealed class JsonShadeCatalogService : IShadeCatalogService
{
    private readonly AppPaths _paths;
    private readonly List<Shade> _shades;
    private readonly object _lock = new();

    public JsonShadeCatalogService(AppPaths paths)
    {
        _paths = paths;
        _shades = JsonStore.Load(paths.ShadesFile, new List<Shade>());
        if (_shades.Count == 0)
        {
            _shades = SeedData.DefaultShades.Select((s, i) => new Shade { Name = s, SortOrder = i }).ToList();
            JsonStore.SaveAtomic(paths.ShadesFile, _shades);
        }
    }

    // Sortiramo abecedno po imenu (A1, A2, A3...)
    public Task<IReadOnlyList<Shade>> GetShadesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Shade>>(_shades.OrderBy(s => s.Name).ToList());

    public Task<Shade> AddShadeAsync(string name, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var s = new Shade { Name = name, SortOrder = _shades.Count };
            _shades.Add(s);
            JsonStore.SaveAtomic(_paths.ShadesFile, _shades);
            return Task.FromResult(s);
        }
    }

    public Task UpdateShadeAsync(Shade shade, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var idx = _shades.FindIndex(s => s.Id == shade.Id);
            if (idx >= 0) _shades[idx] = shade;
            JsonStore.SaveAtomic(_paths.ShadesFile, _shades);
            return Task.CompletedTask;
        }
    }

    public Task DeleteShadeAsync(Guid id, CancellationToken ct = default)
    {
        lock (_lock)
        {
            _shades.RemoveAll(s => s.Id == id);
            JsonStore.SaveAtomic(_paths.ShadesFile, _shades);
            return Task.CompletedTask;
        }
    }
}

// ─────────── Dobavljači ───────────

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

// ─────────── Zalihe / transakcije ───────────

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

// ─────────── Matrica cena ───────────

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
