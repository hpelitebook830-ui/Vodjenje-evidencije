using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Application.ViewModels;

public sealed class BasketSupplierGroup
{
    public string SupplierName { get; }
    public ObservableCollection<BasketItem> Items { get; }
    public int ItemCount => Items.Count;
    public System.Windows.Input.ICommand RemoveCommand { get; }

    public BasketSupplierGroup(string supplierName, IEnumerable<BasketItem> items, System.Windows.Input.ICommand removeCommand)
    {
        SupplierName = supplierName;
        Items = new ObservableCollection<BasketItem>(items);
        RemoveCommand = removeCommand;
    }
}

public partial class NabavkaViewModel : TabViewModelBase
{
    private readonly IMaterialCatalogService _catalog;
    private readonly IInventoryService _inventory;
    private readonly IReceiptArchiveService _receiptArchive;
    private readonly IProcurementOrderService _orders;
    private readonly IShadeCatalogService _shadeService;
    private readonly ISupplierService _supplierService;

    public ObservableCollection<MaterialGroup> Groups { get; } = new();
    public ObservableCollection<MaterialItem> FilteredMaterials { get; } = new();
    public ObservableCollection<BasketItem> Basket { get; } = new();
    public ObservableCollection<BasketSupplierGroup> BasketGroups { get; } = new();
    public ObservableCollection<Shade> AllShades { get; } = new();
    public ObservableCollection<SupplierColumn> Suppliers { get; } = new();

    [ObservableProperty] private MaterialGroup? _selectedGroup;
    [ObservableProperty] private MaterialItem? _selectedMaterial;
    [ObservableProperty] private Shade? _selectedShade;
    [ObservableProperty] private string _dobavljac = string.Empty;
    [ObservableProperty] private string _kolicinaText = string.Empty;
    [ObservableProperty] private string _cenaText = string.Empty;
    [ObservableProperty] private string _rokText = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _prikaziNijansu;

    public NabavkaViewModel(
        IMaterialCatalogService catalog,
        IInventoryService inventory,
        IReceiptArchiveService receiptArchive,
        IShadeCatalogService shadeService,
        IProcurementOrderService orders,
        ISupplierService supplierService)
    {
        Title = "📥 Nabavka";
        _catalog = catalog;
        _inventory = inventory;
        _receiptArchive = receiptArchive;
        _orders = orders;
        _shadeService = shadeService;
        _supplierService = supplierService;
        Basket.CollectionChanged += (_, _) => OsveziGrupeKorpe();
        _ = InitializeAsync();
    }

    public override Task RefreshAsync() => InitializeAsync();

    private void OsveziGrupeKorpe()
    {
        BasketGroups.Clear();
        foreach (var grupa in Basket.GroupBy(s => string.IsNullOrWhiteSpace(s.Draft.Dobavljac)
                     ? "Nepoznat dobavljač"
                     : s.Draft.Dobavljac.Trim())
                 .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            BasketGroups.Add(new BasketSupplierGroup(grupa.Key, grupa, UkloniStavkuCommand));
        }
    }

    public void DodajIzMatrice(IEnumerable<BasketItem> stavke)
    {
        var broj = 0;
        foreach (var stavka in stavke)
        {
            Basket.Add(stavka);
            broj++;
        }

        StatusMessage = broj == 0
            ? "Nema izabranih stavki iz Matrice cena."
            : $"✓ Iz Matrice cena preneto {broj} stavki. Unesite količine u tabeli, pa kreirajte porudžbinu.";
    }

    [RelayCommand]
    private void UkloniStavku(BasketItem? stavka)
    {
        if (stavka == null || !Basket.Remove(stavka)) return;
        StatusMessage = $"✓ Uklonjena stavka: {stavka.Draft.Materijal}.";
    }

    private async Task InitializeAsync()
    {
        var groups = await _catalog.GetGroupsAsync();
        Groups.Clear();
        foreach (var g in groups) Groups.Add(g);

        FilteredMaterials.Clear();
        foreach (var material in (await _catalog.GetMaterialsAsync()).Where(m => m.IsActive))
            FilteredMaterials.Add(material);

        AllShades.Clear();
        foreach (var s in await _shadeService.GetShadesAsync()) AllShades.Add(s);

        Suppliers.Clear();
        foreach (var supplier in await _supplierService.GetSuppliersAsync()) Suppliers.Add(supplier);
    }

    partial void OnSelectedGroupChanged(MaterialGroup? value)
    {
        FilteredMaterials.Clear();
        SelectedMaterial = null;
        SelectedShade = null;
        PrikaziNijansu = false;

        if (value != null)
        {
            var materials = _catalog.GetMaterialsForGroupAsync(value.Id).Result;
            foreach (var m in materials.Where(m => m.IsActive)) FilteredMaterials.Add(m);
        }
    }

    partial void OnSelectedMaterialChanged(MaterialItem? value)
    {
        if (value != null)
        {
            var group = Groups.FirstOrDefault(g => g.Id == value.GroupId);
            PrikaziNijansu = group != null && SeedData.GroupsWithShades.Contains(group.Name);
        }
        else
        {
            PrikaziNijansu = false;
            SelectedShade = null;
        }
    }

    [RelayCommand]
    private async Task DodajUKorpuAsync()
    {
        StatusMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(Dobavljac))
        {
            StatusMessage = "⚠ Unesite dobavljača.";
            return;
        }
        if (SelectedMaterial == null || !SelectedMaterial.IsActive)
        {
            StatusMessage = "⚠ Izaberite materijal.";
            return;
        }

        if (!decimal.TryParse(KolicinaText.Replace(",", "."), out var kolicina) || kolicina <= 0)
        {
            StatusMessage = "⚠ Količina mora biti broj veći od 0.";
            return;
        }

        decimal cena = 0;
        if (!string.IsNullOrWhiteSpace(CenaText)
            && (!decimal.TryParse(CenaText.Replace(",", "."), out cena) || cena < 0))
        {
            StatusMessage = "⚠ Cena mora biti broj nula ili veći.";
            return;
        }

        // ISPRAVLJENO: Prihvata format Dan.Mesec.Godina (npr. 7.10.2027 ili 07.10.2027)
        string parsedRok = string.Empty;
        if (!string.IsNullOrWhiteSpace(RokText))
        {
            var formats = new[] { "d.M.yyyy", "dd.MM.yyyy", "yyyy-MM-dd" };
            if (DateTime.TryParseExact(RokText.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var datum))
            {
                parsedRok = datum.ToString("yyyy-MM-dd");
            }
            else
            {
                StatusMessage = "⚠ Datum roka mora biti u formatu Dan.Mesec.Godina (npr. 7.10.2027) ili GGGG-MM-DD.";
                return;
            }
        }

        var stavka = new StockTransaction
        {
            Tip = TransactionType.Ulaz,
            Datum = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            Dobavljac = Dobavljac.Trim(),
            Kategorija = Groups.FirstOrDefault(g => g.Id == SelectedMaterial.GroupId)?.Name ?? string.Empty,
            Materijal = SelectedMaterial.Name,
            Nijansa = SelectedShade?.Name ?? string.Empty,
            Jedinica = SelectedMaterial.Unit,
            Kolicina = kolicina,
            Cena = cena,
            CenaPoJedinici = kolicina > 0 ? Math.Round(cena / kolicina, 2) : 0,
            RokTrajanja = parsedRok
        };

        Basket.Add(new BasketItem { MaterialId = SelectedMaterial.Id, Draft = stavka });
        StatusMessage = $"✓ Dodato: {stavka.Materijal} ({stavka.Kolicina} {stavka.Jedinica})";

        KolicinaText = string.Empty;
        CenaText = string.Empty;
        RokText = string.Empty;
        SelectedMaterial = null;
        SelectedShade = null;
    }

    [RelayCommand]
    private async Task SacuvajKorpuAsync()
    {
        if (Basket.Count == 0)
        {
            StatusMessage = "⚠ Korpa je prazna.";
            return;
        }

        var bezKolicine = Basket.Count(b => b.Draft.Kolicina <= 0);
        if (bezKolicine > 0)
        {
            StatusMessage = $"⚠ Unesite količinu veću od 0 za svih {bezKolicine} stavki koje nemaju količinu.";
            return;
        }

        var materials = await _catalog.GetMaterialsAsync();
        if (Basket.Any(b => !materials.Any(m => m.Id == b.MaterialId && m.IsActive)))
        {
            StatusMessage = "Uklonite neaktivne ili nepoznate materijale iz korpe pre naručivanja.";
            return;
        }
        var grouped = Basket.GroupBy(b => b.Draft.Dobavljac).ToList();
        foreach (var group in grouped)
        {
            var order = new PurchaseOrder
            {
                OrderNumber = $"N-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                SupplierName = group.Key,
                CreatedAt = DateTime.Now,
                Status = "Otvorena",
                Lines = group.Select(b => new PurchaseOrderLine
                {
                    MaterialId = b.MaterialId != Guid.Empty ? b.MaterialId : materials.FirstOrDefault(m => m.Name == b.Draft.Materijal && m.GroupName == b.Draft.Kategorija)?.Id ?? Guid.Empty,
                    Category = b.Draft.Kategorija,
                    MaterialName = b.Draft.Materijal,
                    Shade = b.Draft.Nijansa,
                    Unit = b.Draft.Jedinica,
                    OrderedQty = b.Draft.Kolicina,
                    UnitPrice = b.Draft.CenaPoJedinici,
                    ExpiryDate = b.Draft.RokTrajanja
                }).ToList()
            };
            await _orders.AddOrderAsync(order);
        }

        StatusMessage = $"✅ Kreirano {grouped.Count} narudžbina sa {Basket.Count} stavki. Zalihe će se promeniti tek pri prijemu robe.";
        Basket.Clear();
    }

    [RelayCommand]
    private void IsprazniKorpu()
    {
        if (Basket.Count == 0) return;
        Basket.Clear();
        StatusMessage = "✓ Korpa ispražnjena.";
    }
}
