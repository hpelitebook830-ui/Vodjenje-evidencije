using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;
using DentalInventory.Domain;

namespace DentalInventory.Application.ViewModels;

public partial class StockItemVm : ObservableObject
{
    public Guid MaterialId { get; init; }
    public string Grupa { get; init; } = "";
    public string Materijal { get; init; } = "";
    public string Nijansa { get; init; } = "";
    public string Jedinica { get; init; } = "";
    public decimal TrenutnoStanje { get; init; }
    public decimal MinimalnaKolicina { get; init; }
    public decimal VecNaruceno { get; init; }
    public decimal ProsecnaDnevnaPotrosnja { get; init; }
    public decimal CiljnaZaliha { get; init; }
    public decimal PredlogZaNabavku { get; init; }
    public string StatusText => MinimalnaKolicina <= 0
        ? "⚪ Bez minimuma"
        : IsNedovoljno
            ? "❌ Ispod minimuma"
            : IsPriKraju
                ? "⚠ Pri kraju"
                : "✅ Dovoljno";
    public bool IsNedovoljno => MinimalnaKolicina > 0 && TrenutnoStanje <= MinimalnaKolicina;
    public bool IsPriKraju => MinimalnaKolicina > 0
        && TrenutnoStanje > MinimalnaKolicina
        && TrenutnoStanje <= MinimalnaKolicina * 1.5m;
    public string DisplayName => string.IsNullOrWhiteSpace(Nijansa) ? Materijal : $"{Materijal} – {Nijansa} ({Jedinica})";
}

public class ActivityVm
{
    public string Datum { get; init; } = "";
    public string Tip { get; init; } = "";
    public string Opis { get; init; } = "";
    public string Kolicina { get; init; } = "";
    public string Ikona => Tip == "ulaz" ? "📥" : "📤";
}

public class WarningVm
{
    public Guid MaterialId { get; init; }
    public string Materijal { get; init; } = "";
    public string Nijansa { get; init; } = "";
    public string Poruka { get; init; } = "";
    public decimal PredlogZaNabavku { get; init; }
    public string Jedinica { get; init; } = "";
}

public partial class StanjeViewModel : TabViewModelBase
{
    private readonly IInventoryService _inventory;
    private readonly IMaterialCatalogService _catalog;
    private readonly IProcurementOrderService _orders;

    public ObservableCollection<StockItemVm> Items { get; } = new();
    private List<StockItemVm> _allItems = new();
    [ObservableProperty] private string _aktivniFilter = "All";
    public ObservableCollection<ActivityVm> Activities { get; } = new();
    public ObservableCollection<WarningVm> Warnings { get; } = new();

    [ObservableProperty] private int _ukupnoMaterijala;
    [ObservableProperty] private int _dovoljnoNaZalihama;
    [ObservableProperty] private int _priKrajuNaZalihama;
    [ObservableProperty] private int _nedovoljnoNaZalihama;
    [ObservableProperty] private int _bezMinimumaCount;
    [ObservableProperty] private int _uTokuNarudzbi;
    [ObservableProperty] private string _poslednjaNarudzbina = "—";

    [ObservableProperty] private bool _prikaziSamoNedovoljne;

    // NOVO: događaj za dodavanje u korpu
    public event Func<Guid, string, string, decimal, string, Task>? DodajUNarudzbinuRequested;

    public StanjeViewModel(IInventoryService inventory, IMaterialCatalogService catalog, IProcurementOrderService orders)
    {
        Title = "📦 Stanje";
        _inventory = inventory;
        _catalog = catalog;
        _orders = orders;
        _ = LoadDataAsync();
    }

    public override Task RefreshAsync() => LoadDataAsync();

    [RelayCommand]
    private async Task OsveziAsync()
    {
        await LoadDataAsync();
    }

    [RelayCommand]
    private void FiltrirajKarticom(string filter)
    {
        AktivniFilter = AktivniFilter == filter ? "All" : filter;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        IEnumerable<StockItemVm> source = PrikaziSamoNedovoljne
            ? _allItems.Where(i => i.PredlogZaNabavku > 0)
            : _allItems;

        IEnumerable<StockItemVm> filtered = AktivniFilter switch
        {
            "Enough" => source.Where(i => i.MinimalnaKolicina > 0 && !i.IsNedovoljno && !i.IsPriKraju),
            "Near" => source.Where(i => i.IsPriKraju),
            "Low" => source.Where(i => i.IsNedovoljno),
            "NoMinimum" => source.Where(i => i.MinimalnaKolicina <= 0),
            "Pending" => source.Where(i => i.VecNaruceno > 0),
            "Reorder" => source.Where(i => i.PredlogZaNabavku > 0),
            _ => source
        };

        Items.Clear();
        foreach (var item in filtered) Items.Add(item);
    }

    [RelayCommand]
    private void PrikaziSamoNedovoljneToggle()
    {
        PrikaziSamoNedovoljne = !PrikaziSamoNedovoljne;
        _ = LoadDataAsync();
    }

    [RelayCommand]
    private async Task DodajUNarudzbinu(StockItemVm? item)
    {
        if (item == null) return;

        // Klik na status u tabeli dodaje baš taj materijal u prvi slobodan red Matrice cena.
        if (DodajUNarudzbinuRequested != null)
            await DodajUNarudzbinuRequested.Invoke(item.MaterialId, item.Materijal, item.Nijansa, item.PredlogZaNabavku, item.Jedinica);
    }

    [RelayCommand]
    private async Task NaruciPreporucenuKolicinu(StockItemVm? item)
    {
        if (item == null) return;

        // Sačekaj da se stavka zaista upiše u Poređenje cena pre završetka komande.
        // Kada nema predložene količine, dodajemo materijal sa količinom 0
        // kako bi korisnik mogao naknadno da unese količinu u Nabavci.
        if (DodajUNarudzbinuRequested is not null)
        {
            await DodajUNarudzbinuRequested.Invoke(
                item.MaterialId,
                item.Materijal,
                item.Nijansa,
                Math.Max(0m, item.PredlogZaNabavku),
                item.Jedinica);
        }
    }

    private async Task LoadDataAsync()
    {
        var groups = await _catalog.GetGroupsAsync();
        var materials = await _catalog.GetMaterialsAsync();
        var transactions = await _inventory.GetTransactionsAsync();
        var orders = await _orders.GetOrdersAsync();
        var pendingByMaterial = orders.Where(o => o.Status != "Zatvorena")
            .SelectMany(o => o.Lines).Where(l => l.RemainingQty > 0)
            .GroupBy(l => (Category: l.Category, Material: l.MaterialName, Shade: l.Shade ?? string.Empty))
            .ToDictionary(g => g.Key, g => g.Sum(l => l.RemainingQty));

        var groupDict = groups.ToDictionary(g => g.Id, g => g.Name);

        Items.Clear();
        Activities.Clear();
        Warnings.Clear();
        var allItems = new List<StockItemVm>();

        int dovoljno = 0, priKraju = 0, nedovoljno = 0;

        foreach (var mat in materials.Where(m => m.IsActive))
        {
            var grupa = groupDict.TryGetValue(mat.GroupId, out var gn) ? gn : "Nepoznato";
            
            var shade = mat.Shade ?? string.Empty;
            var stanje = await _inventory.GetStockOnHandAsync(mat.Name, shade);
            decimal minKolicina = mat.MinStockLevel;
            var key = (Category: grupa, Material: mat.Name, Shade: shade);
            decimal naruceno = pendingByMaterial.GetValueOrDefault(key, 0m);
            var periodStart = DateTime.Today.AddDays(-90);
            decimal potroseno = transactions
                .Where(t => t.Tip == TransactionType.Izlaz && t.Materijal == mat.Name && (t.Nijansa ?? "") == shade)
                .Where(t => DateTime.TryParse(t.Datum, out var dt) && dt >= periodStart && dt <= DateTime.Now)
                .Sum(t => t.Kolicina);
            // Stabilan prosek za poslednjih 90 dana; bez naglog skoka zbog jedne nedavne potrošnje.
            decimal prosecnaDnevnaPotrosnja = potroseno / 90m;
            decimal target = Math.Max(minKolicina,
                prosecnaDnevnaPotrosnja * (Math.Max(0, mat.LeadTimeDays) + Math.Max(0, mat.CoverageDays) + Math.Max(0, mat.SafetyReserveDays))
                + Math.Max(0, mat.ManualSafetyReserveQty));
            bool isNedovoljno = minKolicina > 0 && stanje <= minKolicina;
            bool isPriKraju = minKolicina > 0 && stanje > minKolicina && stanje <= minKolicina * 1.5m;

            if (isNedovoljno) nedovoljno++;
            else if (isPriKraju) priKraju++;
            else if (minKolicina > 0) dovoljno++;

            decimal predlog = Math.Max(0, target - stanje - naruceno);
            var stockItem = new StockItemVm
            {
                MaterialId = mat.Id,
                Grupa = grupa,
                Materijal = mat.Name,
                Nijansa = mat.Shade ?? "",
                Jedinica = mat.Unit,
                TrenutnoStanje = stanje,
                MinimalnaKolicina = minKolicina,
                VecNaruceno = naruceno,
                ProsecnaDnevnaPotrosnja = prosecnaDnevnaPotrosnja,
                CiljnaZaliha = target,
                PredlogZaNabavku = predlog
            };
            allItems.Add(stockItem);
            if (!PrikaziSamoNedovoljne || predlog > 0)
                Items.Add(stockItem);

            if (predlog > 0)
            {
                Warnings.Add(new WarningVm
                {
                    MaterialId = mat.Id,
                    Materijal = mat.Name,
                    Nijansa = mat.Shade ?? "",
                    Jedinica = mat.Unit,
                    PredlogZaNabavku = predlog,
                    Poruka = $"{mat.Name} – stanje {stanje}, naručeno {naruceno}, ciljna zaliha {target}. Predlog: {predlog} {mat.Unit}."
                });
            }
        }

        // Čuvamo kompletnu listu i kada je uključen prikaz samo stavki za nabavku,
        // da kartice i njihovi filteri uvek rade nad svim materijalima.
        _allItems = allItems.OrderBy(i => i.Grupa).ThenBy(i => i.Materijal).ToList();
        ApplyFilter();

        UkupnoMaterijala = _allItems.Count;
        DovoljnoNaZalihama = dovoljno;
        PriKrajuNaZalihama = priKraju;
        NedovoljnoNaZalihama = nedovoljno;
        BezMinimumaCount = _allItems.Count(i => i.MinimalnaKolicina <= 0);

        var recent = transactions.Take(5).ToList();
        foreach (var t in recent)
        {
            Activities.Add(new ActivityVm
            {
                Datum = t.Datum.Length >= 10 ? t.Datum[..10] : t.Datum,
                Tip = t.Tip == TransactionType.Ulaz ? "ulaz" : "izlaz",
                Opis = $"{t.Materijal} {(string.IsNullOrEmpty(t.Nijansa) ? "" : "– " + t.Nijansa)} " +
                       $"{(string.IsNullOrEmpty(t.Dobavljac) ? "" : "– " + t.Dobavljac)}",
                Kolicina = $"{t.Kolicina} {t.Jedinica}"
            });
        }

        var lastUlaz = transactions.FirstOrDefault(t => t.Tip == TransactionType.Ulaz);
        PoslednjaNarudzbina = lastUlaz != null && lastUlaz.Datum.Length >= 10
            ? lastUlaz.Datum[..10]
            : "—";

        UTokuNarudzbi = orders.Count(o => o.Status != "Zatvorena");
    }
}