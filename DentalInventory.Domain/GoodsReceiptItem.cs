namespace DentalInventory.Domain;

/// <summary>
/// Stavka prijema robe — korisnik unosi stvarno primljenu količinu ("stiglo").
/// Prevod Python logike iz <c>_prozor_provera_ocr</c> + potvrde prijema.
/// </summary>
public sealed class GoodsReceiptItem
{
    public Guid RowId { get; init; }
    public Guid MaterialId { get; init; }
    public string MaterialName { get; init; } = string.Empty;
    public decimal PlannedQty { get; init; }
    public decimal? ReceivedQty { get; set; }
    public bool IsIncluded { get; set; } = true;
}