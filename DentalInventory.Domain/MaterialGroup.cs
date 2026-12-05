namespace DentalInventory.Domain;

/// <summary>
/// Kategorija / grupa materijala (npr. Anestetici, Kompoziti, Potrošni materijal).
/// </summary>
public sealed class MaterialGroup
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }

    /// <summary>
    /// Podrazumevana jedinica mere za ovu grupu (npr. "ampula", "g", "ml", "kom").
    /// Prevod Python <c>PODRAZUME_VANE_KATEGORIJE</c>.
    /// </summary>
    public string DefaultUnit { get; set; } = "kom";
}