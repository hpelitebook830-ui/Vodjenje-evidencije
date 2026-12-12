using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DentalInventory.Application.Abstractions;
using DentalInventory.Domain;

namespace DentalInventory.Application.ViewModels;

public sealed class DashboardOrderVm
{
    public string Dobavljac { get; init; } = "";
    public string Narudzbina { get; init; } = "";
    public string Materijal { get; init; } = "";
    public decimal Preostalo { get; init; }
    public string Jedinica { get; init; } = "";
    public decimal Vrednost { get; init; }
    public string Datum { get; init; } = "";
}

public sealed class DashboardActivityVm
{
    public string Datum { get; init; } = "";
    public string Opis { get; init; } = "";
    public string Kolicina { get; init; } = "";
    public string Tip { get; init; } = "";
}

public partial class PocetnaViewModel : TabViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly IMaterialCatalogService _catalog;
    private readonly IProcurementOrderService _orders;

    public ObservableCollection<DashboardOrderVm> PorudzbineNaCekanju { get; } = new();
    public ObservableCollection<DashboardActivityVm> PoslednjeAktivnosti { get; } = new();

    [ObservableProperty] private int _otvorenePorudzbine;
    [ObservableProperty] private int _stavkeZaPrijem;
    [ObservableProperty] private decimal _vrednostNaCekanju;
    [ObservableProperty] private decimal _nabavkaOvogMeseca;
    [ObservableProperty] private int _materijaliZaNarucivanje;
    [ObservableProperty] private int _ukupnoMaterijala;
    [ObservableProperty] private int _brojTrosenjaOvogMeseca;
    [ObservableProperty] private string _mesecniPeriod = DateTime.Today.ToString("MMMM yyyy");

    public PocetnaViewModel(IInventoryService inventory, IMaterialCatalogService catalog, IProcurementOrderService orders)
    {
        Title = "🏠 Početna";
        _inventory = inventory;
        _catalog = catalog;
        _orders = orders;
    }

    public override Task RefreshAsync() => UcitajAsync();

    private async Task UcitajAsync()
    {
        var transactions = await _inventory.GetTransactionsAsync();
        var orders = await _orders.GetOrdersAsync();
        var materials = await _catalog.GetMaterialsAsync();
        var groups = await _catalog.GetGroupsAsync();
        var groupNames = groups.ToDictionary(g => g.Id, g => g.Name);

        var otvorene = orders
            .SelectMany(o => o.Lines.Where(l => l.RemainingQty > 0)
                .Select(l => new { Order = o, Line = l }))
            .OrderBy(x => x.Order.SupplierName)
            .ThenBy(x => x.Order.CreatedAt)
            .ToList();

        OtvorenePorudzbine = orders.Count(o => o.Lines.Any(l => l.RemainingQty > 0));
        StavkeZaPrijem = otvorene.Count;
        VrednostNaCekanju = otvorene.Sum(x => x.Line.RemainingQty * x.Line.UnitPrice);
        materials = materials.Where(m => m.IsActive).ToList();
        UkupnoMaterijala = materials.Count;

        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var monthTransactions = transactions
            .Select(t => new { Transaction = t, Date = DateTime.TryParse(t.Datum, out var dt) ? dt : DateTime.MinValue })
            .Where(x => x.Date >= monthStart && x.Date < monthStart.AddMonths(1))
            .ToList();

        NabavkaOvogMeseca = monthTransactions
            .Where(x => x.Transaction.Tip == TransactionType.Ulaz)
            .Sum(x => x.Transaction.Cena);
        BrojTrosenjaOvogMeseca = monthTransactions
            .Count(x => x.Transaction.Tip == TransactionType.Izlaz);

        PorudzbineNaCekanju.Clear();
        foreach (var item in otvorene.Take(12))
        {
            PorudzbineNaCekanju.Add(new DashboardOrderVm
            {
                Dobavljac = item.Order.SupplierName,
                Narudzbina = item.Order.OrderNumber,
                Materijal = string.IsNullOrWhiteSpace(item.Line.Shade) ? item.Line.MaterialName : $"{item.Line.MaterialName} – {item.Line.Shade}",
                Preostalo = item.Line.RemainingQty,
                Jedinica = item.Line.Unit,
                Vrednost = item.Line.RemainingQty * item.Line.UnitPrice,
                Datum = item.Order.CreatedAt.ToString("dd.MM.yyyy.")
            });
        }

        var pendingByMaterial = otvorene
            .GroupBy(x => (x.Line.MaterialName, x.Line.Shade))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Line.RemainingQty));

        int reorder = 0;
        var periodStart = DateTime.Today.AddDays(-90);
        foreach (var material in materials)
        {
            var shade = material.Shade ?? "";
            var stock = await _inventory.GetStockOnHandAsync(material.Name, shade);
            var pending = pendingByMaterial.GetValueOrDefault((material.Name, shade), 0m);
            var consumed90Days = transactions
                .Where(t => t.Tip == TransactionType.Izlaz && t.Materijal == material.Name && (t.Nijansa ?? "") == shade)
                .Where(t => DateTime.TryParse(t.Datum, out var dt) && dt >= periodStart && dt <= DateTime.Now)
                .Sum(t => t.Kolicina);
            var averageDaily = consumed90Days / 90m;
            var target = Math.Max(material.MinStockLevel,
                averageDaily * (Math.Max(0, material.LeadTimeDays) + Math.Max(0, material.CoverageDays) + Math.Max(0, material.SafetyReserveDays))
                + Math.Max(0, material.ManualSafetyReserveQty));
            if (target - stock - pending > 0)
                reorder++;
        }
        MaterijaliZaNarucivanje = reorder;

        PoslednjeAktivnosti.Clear();
        foreach (var t in transactions
            .OrderByDescending(t => DateTime.TryParse(t.Datum, out var dt) ? dt : DateTime.MinValue)
            .Take(8))
        {
            PoslednjeAktivnosti.Add(new DashboardActivityVm
            {
                Datum = t.Datum.Length >= 10 ? t.Datum[..10] : t.Datum,
                Opis = $"{t.Materijal}{(string.IsNullOrWhiteSpace(t.Nijansa) ? "" : " – " + t.Nijansa)}{(string.IsNullOrWhiteSpace(t.Dobavljac) ? "" : " • " + t.Dobavljac)}",
                Kolicina = $"{t.Kolicina:0.##} {t.Jedinica}",
                Tip = t.Tip == TransactionType.Ulaz ? "📥 Prijem" : "📤 Trošenje"
            });
        }
    }
}
