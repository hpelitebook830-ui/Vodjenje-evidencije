namespace DentalInventory.Domain;

public sealed class SupplierColumn
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = "Novi dobavljač";
    public int SortOrder { get; set; }
    public string Address { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string ContactPerson { get; set; } = string.Empty;
    public string TaxNumber { get; set; } = string.Empty;
    public string RegistrationNumber { get; set; } = string.Empty;
    public string BankAccount { get; set; } = string.Empty;
    public string Website { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
}