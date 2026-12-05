namespace DentalInventory.Domain;

/// <summary>
/// Stavka u korpi za Nabavku — još nije sačuvana u <c>stomatoloske_nabavke.json</c>.
/// Prevod Python <c>self.korpa</c> liste.
/// </summary>
public sealed class BasketItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid MaterialId { get; set; }
    public StockTransaction Draft { get; set; } = new();
    public DateTime Dodato { get; init; } = DateTime.Now;
}