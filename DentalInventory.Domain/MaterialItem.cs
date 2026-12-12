namespace DentalInventory.Domain;

public sealed class MaterialItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid GroupId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Shade { get; set; }
    public string Unit { get; set; } = "kom";
    public decimal MinStockLevel { get; set; }
    // Neaktivan materijal ostaje sačuvan u katalogu i istoriji, ali se ne nudi u svakodnevnom radu.
    public bool IsActive { get; set; } = true;
    // Parametri pametne nabavke; bezbedne podrazumevane vrednosti za postojeće JSON kataloge.
    public int LeadTimeDays { get; set; } = 5;
    public int CoverageDays { get; set; } = 15;
    public int SafetyReserveDays { get; set; } = 5;
    public decimal ManualSafetyReserveQty { get; set; }

    // NOVO: Ime grupe (popunjava se pri učitavanju, ne čuva se u JSON-u)
    [System.Text.Json.Serialization.JsonIgnore]
    public string GroupName { get; set; } = string.Empty;

    public string DisplayName =>
        string.IsNullOrWhiteSpace(Shade) && string.IsNullOrWhiteSpace(Unit)
            ? Name
            : $"{Name}{(string.IsNullOrWhiteSpace(Shade) ? "" : $" – {Shade}")}" +
              $"{(string.IsNullOrWhiteSpace(Unit) ? "" : $" ({Unit})")}";
}