namespace DentalInventory.Domain;

public sealed class PurchaseOrder
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string OrderNumber { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string Status { get; set; } = "Otvorena";
    public List<PurchaseOrderLine> Lines { get; set; } = new();
}

public sealed class PurchaseOrderLine
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid MaterialId { get; set; }
    public string Category { get; set; } = string.Empty;
    public string MaterialName { get; set; } = string.Empty;
    public string Shade { get; set; } = string.Empty;
    public string Unit { get; set; } = "kom";
    public decimal OrderedQty { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal UnitPrice { get; set; }
    public string ExpiryDate { get; set; } = string.Empty;
    public decimal RemainingQty => Math.Max(0, OrderedQty - ReceivedQty);
}
