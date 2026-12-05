namespace DentalInventory.Domain;

public sealed record OrderLine(
    Guid RowId,
    Guid MaterialId,
    string MaterialName,
    decimal? UnitPrice,
    decimal PlannedQty);

public sealed class OrderListBySupplier
{
    public Guid SupplierId { get; init; }
    public string SupplierName { get; init; } = string.Empty;
    public List<OrderLine> Lines { get; } = new();
    public decimal EstimatedTotal => Lines.Sum(l => (l.UnitPrice ?? 0) * l.PlannedQty);
}