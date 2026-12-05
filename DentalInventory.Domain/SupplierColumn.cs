namespace DentalInventory.Domain;

public sealed class SupplierColumn
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "Novi dobavljač";
    public int SortOrder { get; set; }
}