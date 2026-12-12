using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DentalInventory.Application.Abstractions;
using DentalInventory.Application.Seed;
using DentalInventory.Domain;

namespace DentalInventory.Application.ViewModels;

public partial class TrosenjeViewModel : TabViewModelBase
{
    private readonly IMaterialCatalogService _catalog;
    private readonly IInventoryService _inventory;
    private readonly IShadeCatalogService _shadeService;

    public ObservableCollection<MaterialGroup> Groups { get; } = new();
    public ObservableCollection<MaterialItem> FilteredMaterials { get; } = new();
    public ObservableCollection<Shade> AllShades { get; } = new();

    [ObservableProperty] private MaterialGroup? _selectedGroup;
    [ObservableProperty] private MaterialItem? _selectedMaterial;
    [ObservableProperty] private Shade? _selectedShade;
    [ObservableProperty] private string _kolicinaText = string.Empty;
    [ObservableProperty] private string _napomena = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string _trenutnoStanjeText = "—";
    [ObservableProperty] private bool _prikaziNijansu;

    public TrosenjeViewModel(
        IMaterialCatalogService catalog,
        IInventoryService inventory,
        IShadeCatalogService shadeService)
    {
        Title = "📤 Trošenje";
        _catalog = catalog;
        _inventory = inventory;
        _shadeService = shadeService;
        _ = InitializeAsync();
    }

    public override Task RefreshAsync() => InitializeAsync();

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
    }

    partial void OnSelectedGroupChanged(MaterialGroup? value)
    {
        FilteredMaterials.Clear();
        SelectedMaterial = null;
        SelectedShade = null;
        PrikaziNijansu = false;
        TrenutnoStanjeText = "—";

        if (value != null)
        {
            var materials = _catalog.GetMaterialsForGroupAsync(value.Id).GetAwaiter().GetResult().Where(m => m.IsActive);
            foreach (var m in materials) FilteredMaterials.Add(m);
        }
    }

    partial void OnSelectedMaterialChanged(MaterialItem? value)
    {
        if (value != null)
        {
            var group = Groups.FirstOrDefault(g => g.Id == value.GroupId);
            PrikaziNijansu = group != null && SeedData.GroupsWithShades.Contains(group.Name);
            _ = UpdateStockAsync();
        }
        else
        {
            PrikaziNijansu = false;
            SelectedShade = null;
            TrenutnoStanjeText = "—";
        }
    }

    partial void OnSelectedShadeChanged(Shade? value)
    {
        _ = UpdateStockAsync();
    }

    private async Task UpdateStockAsync()
    {
        if (SelectedMaterial == null)
        {
            TrenutnoStanjeText = "—";
            return;
        }

        var shade = SelectedShade?.Name ?? "";
        var stanje = await _inventory.GetStockOnHandAsync(SelectedMaterial.Name, shade);
        TrenutnoStanjeText = $"{stanje:0.##} {SelectedMaterial.Unit}";
    }

    [RelayCommand]
    private async Task ZabeleziTrosenjeAsync()
    {
        StatusMessage = string.Empty;

        if (SelectedMaterial == null) { StatusMessage = "⚠ Izaberite materijal."; return; }

        if (!decimal.TryParse(KolicinaText.Replace(",", "."), out var kolicina) || kolicina <= 0)
        {
            StatusMessage = "⚠ Količina mora biti broj veći od 0.";
            return;
        }

        var shade = SelectedShade?.Name ?? "";
        var trenutno = await _inventory.GetStockOnHandAsync(SelectedMaterial.Name, shade);

        if (kolicina > trenutno)
        {
            StatusMessage = $"⚠ Na stanju je samo {trenutno:0.##} {SelectedMaterial.Unit}. Ne možete potrošiti više.";
            return;
        }

        var stavka = new StockTransaction
        {
            Tip = TransactionType.Izlaz,
            Datum = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            Kategorija = Groups.FirstOrDefault(g => g.Id == SelectedMaterial.GroupId)?.Name ?? string.Empty,
            Materijal = SelectedMaterial.Name,
            Nijansa = shade,
            Jedinica = SelectedMaterial.Unit,
            Kolicina = kolicina,
            Napomena = Napomena.Trim()
        };

        await _inventory.AddTransactionAsync(stavka);
        StatusMessage = $"✅ Uspešno zabeleženo trošenje: {stavka.Materijal} ({stavka.Kolicina} {stavka.Jedinica})";

        KolicinaText = string.Empty;
        Napomena = string.Empty;
        SelectedMaterial = null;
        SelectedShade = null;
        TrenutnoStanjeText = "—";
    }
}