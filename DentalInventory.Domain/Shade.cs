namespace DentalInventory.Domain;

/// <summary>
/// Nijansa (shade) — npr. A1, A2, A3, BL2. Centralna lista, deljena između materijala.
/// </summary>
public sealed class Shade
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}