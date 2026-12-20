namespace DentalInventory.Domain;

public sealed class PriceMatrixRow
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? GroupId { get; set; }
    public Guid? MaterialId { get; set; }
    // Količina predložena za naručivanje iz Pregleda stanja.
    public decimal PlannedQty { get; set; }
    public Dictionary<Guid, SupplierOfferCell> Offers { get; set; } = new();
}

public sealed class SupplierOfferCell
{
    public Guid RowId { get; init; }
    public Guid SupplierId { get; init; }
    public decimal? Price { get; set; }
    public bool IsSelected { get; set; }
}