namespace DentalInventory.Domain;

/// <summary>
/// Jedna transakcija zaliha — bilo ulaz (nabavka) ili izlaz (trošenje).
/// Prevod Python liste <c>podaci</c> (flat array sa "tip": "ulaz"/"izlaz").
/// </summary>
public sealed class StockTransaction
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public TransactionType Tip { get; set; }

    /// <summary>Datum i vreme, format "yyyy-MM-dd HH:mm" (kao Python).</summary>
    public string Datum { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

    /// <summary>Samo za ulaz.</summary>
    public string Dobavljac { get; set; } = string.Empty;

    public string Kategorija { get; set; } = string.Empty;
    public string Materijal { get; set; } = string.Empty;
    public string Nijansa { get; set; } = string.Empty;
    public string Jedinica { get; set; } = "kom";

    public decimal Kolicina { get; set; }

    /// <summary>Ukupna cena (samo za ulaz). Za izlaz je 0.</summary>
    public decimal Cena { get; set; }

    /// <summary>Cena / količina (samo za ulaz). Za izlaz je 0.</summary>
    public decimal CenaPoJedinici { get; set; }

    /// <summary>Rok trajanja "yyyy-MM-dd" (samo za ulaz).</summary>
    public string RokTrajanja { get; set; } = string.Empty;

    /// <summary>Relativna putanja do arhiviranog računa (npr. "racuni/2024-05-12_103045_Apoteka.jpg").</summary>
    public string RacunFajl { get; set; } = string.Empty;

    /// <summary>Samo za izlaz.</summary>
    public string Napomena { get; set; } = string.Empty;

    /// <summary>
    /// Vraća "stanje" efekat: +Kolicina za ulaz, -Kolicina za izlaz.
    /// Ekvivalent Python <c>stanje_materijala</c> sabiranja.
    /// </summary>
    public decimal EfekatNaStanje =>
        Tip == TransactionType.Ulaz ? Kolicina : -Kolicina;
}