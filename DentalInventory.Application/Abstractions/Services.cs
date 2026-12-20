using DentalInventory.Domain;

namespace DentalInventory.Application.Abstractions;

// ─────────── Katalog ───────────

public interface IMaterialCatalogService
{
    Task<IReadOnlyList<MaterialGroup>> GetGroupsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<MaterialItem>> GetMaterialsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<MaterialItem>> GetMaterialsForGroupAsync(Guid groupId, CancellationToken ct = default);
    Task<MaterialGroup> AddGroupAsync(string name, string defaultUnit, CancellationToken ct = default);
    Task UpdateGroupAsync(MaterialGroup group, CancellationToken ct = default); // DODATO
    Task<MaterialItem> AddMaterialAsync(MaterialItem item, CancellationToken ct = default);
    Task UpdateMaterialAsync(MaterialItem item, CancellationToken ct = default);
    Task DeleteMaterialAsync(Guid id, CancellationToken ct = default);
    Task DeleteGroupAsync(Guid id, CancellationToken ct = default);
    Task<bool> GroupHasShadesAsync(Guid groupId, CancellationToken ct = default);
}

public interface IShadeCatalogService
{
    Task<IReadOnlyList<Shade>> GetShadesAsync(CancellationToken ct = default);
    Task<Shade> AddShadeAsync(string name, CancellationToken ct = default);
    Task UpdateShadeAsync(Shade shade, CancellationToken ct = default); // DODATO
    Task DeleteShadeAsync(Guid id, CancellationToken ct = default);
}

public interface ISupplierService
{
    Task<IReadOnlyList<SupplierColumn>> GetSuppliersAsync(CancellationToken ct = default);
    Task<SupplierColumn> AddSupplierAsync(string name, CancellationToken ct = default);
    Task UpdateSupplierAsync(SupplierColumn supplier, CancellationToken ct = default); // DODATO
    Task DeleteSupplierAsync(Guid id, CancellationToken ct = default);
}

// ─────────── Zalihe / transakcije ───────────
// ... (ostalo ostaje isto)
public interface IInventoryService
{
    Task<IReadOnlyList<StockTransaction>> GetTransactionsAsync(CancellationToken ct = default);
    Task AddTransactionAsync(StockTransaction tx, CancellationToken ct = default);
    Task UpdateTransactionAsync(StockTransaction tx, CancellationToken ct = default);
    Task DeleteTransactionAsync(Guid id, CancellationToken ct = default);
    Task<decimal> GetStockOnHandAsync(string material, string shade = "", CancellationToken ct = default);
    Task PostGoodsReceiptAsync(Guid supplierId, IReadOnlyList<GoodsReceiptItem> items, string? documentRef = null, CancellationToken ct = default);
}

// ─────────── Matrica cena ───────────
public interface IPriceMatrixService
{
    Task SaveDraftAsync(Guid matrixId, IEnumerable<PriceMatrixRow> rows, IEnumerable<SupplierColumn> suppliers, CancellationToken ct = default);
    Task<(IReadOnlyList<PriceMatrixRow> Rows, IReadOnlyList<SupplierColumn> Suppliers)> LoadDraftAsync(Guid matrixId, CancellationToken ct = default);
}

// ─────────── Backup / izveštaji / arhiva ───────────
public interface IBackupService
{
    Task<string?> CreateBackupAsync(CancellationToken ct = default);
    Task<string?> CreateBackupAsync(string destinationRoot, CancellationToken ct = default);
    Task<string?> GetLastBackupTimestampAsync(CancellationToken ct = default);
    string BackupFolder { get; }
}

public interface IReportExportService
{
    Task<string> ExportStockAndTransactionsExcelAsync(CancellationToken ct = default);
    Task<string> ExportTransactionsCsvAsync(CancellationToken ct = default);
    Task<string> ExportMonthlyReportExcelAsync(int year, int month, CancellationToken ct = default);
}

public interface IReceiptArchiveService
{
    Task<string> ArchiveAsync(string originalPath, string supplier, CancellationToken ct = default);
    string RacuniFolder { get; }
}

// ─────────── Poslovne logike (implementacija kasnije) ───────────
public interface IReorderListService { Task<IReadOnlyList<ReorderLine>> GetReorderListAsync(CancellationToken ct = default); }
public sealed record ReorderLine(string Supplier, string Material, string Shade, decimal Stock, decimal MinStock, decimal RecommendedQty, string Unit);
public interface ISupplierRankingService { Task<SupplierRankingResult> ComputeAsync(CancellationToken ct = default); }
public sealed record SupplierRankingResult(IReadOnlyList<(string Supplier, int CheapestCount)> CheapestRanking, IReadOnlyList<(string Supplier, decimal TotalSpent)> SpendingRanking, IReadOnlyList<(string Material, string Shade, IReadOnlyList<(string Supplier, decimal Price, string Unit)> Prices)> Details);
public interface IExpiryAlertService { Task<IReadOnlyList<ExpiryAlert>> GetExpiringAsync(int withinDays = 60, CancellationToken ct = default); }
public sealed record ExpiryAlert(string Material, string Shade, string Supplier, string ExpiryDate, int DaysLeft);
public interface IMonthlyReportService { Task<MonthlyReport> GetAsync(int year, int month, CancellationToken ct = default); }
public sealed record MonthlyReport(int Year, int Month, IReadOnlyList<StockTransaction> Ulazi, IReadOnlyList<StockTransaction> Izlazi, IReadOnlyList<(string Material, string Shade, decimal InQty, decimal OutQty, decimal Remaining, decimal Spent)> Summary);

// ─────────── OCR ───────────
public interface IOcrService { bool IsAvailable { get; } Task<OcrResult> ReadAsync(string filePath, CancellationToken ct = default); }
public sealed record OcrResult(string RawText, string Source, string Supplier, string Date, string Expiry, IReadOnlyList<OcrLine> Lines);
public sealed record OcrLine(string Material, string Shade, decimal Quantity, decimal Price);

public interface IProcurementOrderService
{
    Task<IReadOnlyList<PurchaseOrder>> GetOrdersAsync(CancellationToken ct = default);
    Task AddOrderAsync(PurchaseOrder order, CancellationToken ct = default);
    Task UpdateOrderAsync(PurchaseOrder order, CancellationToken ct = default);
}
